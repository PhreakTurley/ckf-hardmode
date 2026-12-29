using System;
using System.Collections.Generic;

namespace CKFHardMode;

// The same horizontal position can have several walkable surfaces. Keep each
// return separate through triangulation, including returns with no warning.
internal sealed class ConeGrid
{
    internal enum Zone { Clear, Half, Full, Edge }
    internal readonly record struct Point(float X, float Y, float Z)
    {
        internal static Point Mid(Point a, Point b) =>
            new((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
    }

    internal readonly record struct Sample(Point Position, Zone Warning);
    internal readonly record struct Face(int A, int B, int C);
    private readonly List<List<Sample>> floors = new();
    private readonly Dictionary<(Point, Point), Point> crossings = new();
    private readonly Dictionary<Sample, int> indices = new();
    private readonly HashSet<(int, int)> perimeter = new();
    internal readonly List<Point> Sites = new();
    internal readonly List<Face> Faces = new();
    internal readonly List<Sample> Vertices = new();
    internal readonly List<int> Triangles = new();
    internal int Surfaces { get; private set; }
    internal float Pitch { get; }

    internal ConeGrid(Point origin, float yaw, float angle, float range)
    {
        if (!(range > 0 && range <= 100 && angle > 0 && angle <= 360) ||
            !float.IsFinite(yaw)) return;

        float arc = angle * (MathF.PI / 180);
        Pitch = MathF.Max(.32f, range * MathF.Sqrt(arc / 2300));
        int rings = Math.Max(2, (int)MathF.Ceiling(range / Pitch));
        int previous = 0, priorSteps = 0;
        for (int r = 0; r <= rings; r++)
        {
            // Probe just inside the strict angle and distance limits.
            float radius = (range - .002f) * r / rings;
            int steps = r == 0 ? 0 : Math.Max(2, (int)MathF.Ceiling(radius * arc / Pitch));
            int current = Sites.Count;
            for (int i = 0; i <= steps; ++i)
            {
                float a = yaw * (MathF.PI / 180) +
                    (i / (float)Math.Max(steps, 1) - .5f) * arc * .9999f;
                Sites.Add(new Point(origin.X + radius * MathF.Sin(a), origin.Y,
                    origin.Z + radius * MathF.Cos(a)));
                floors.Add(null);
            }
            // Merge the two angular sequences to join rings without cracks.
            int inner = 0, outer = 0;
            while (inner < priorSteps || outer < steps)
            {
                if (outer == steps || (inner + 1) * steps < (outer + 1) * priorSteps)
                    Faces.Add(new Face(previous + inner, current + outer, previous + ++inner));
                else
                    Faces.Add(new Face(previous + inner, current + outer, current + ++outer));
            }
            previous = current;
            priorSteps = steps;
        }
    }

    // Probe the whole vertical span even after hitting the first floor.
    internal const float SearchRadius = 1.1f;
    internal static IEnumerable<float> Levels(float height)
    {
        yield return 0;
        for (float y = 2; y - 1 < height; y += 2)
        {
            yield return y;
            yield return -y;
        }
    }

    internal bool Accept(int index, Point p)
    {
        var site = Sites[index];
        float dx = p.X - site.X, dz = p.Z - site.Z;
        if (!float.IsFinite(p.Y) || !(dx * dx + dz * dz <= .16f * Pitch * Pitch)) return false;
        if (floors[index] != null)
            foreach (var hit in floors[index])
                if (MathF.Abs(hit.Position.Y - p.Y) < .45f) return false;
        return true;
    }

    internal void Add(int index, Sample hit) => (floors[index] ??= new()).Add(hit);

    private static bool Connected(Point a, Point b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return MathF.Abs(a.Y - b.Y) <= MathF.Min(.8f, .14f + MathF.Sqrt(dx * dx + dz * dz));
    }

    private static Sample? Nearest(List<Sample> hits, Point anchor)
    {
        Sample? best = null;
        float distance = float.MaxValue;
        foreach (var hit in hits)
        {
            float delta = MathF.Abs(hit.Position.Y - anchor.Y);
            if (delta >= distance || !Connected(anchor, hit.Position)) continue;
            best = hit;
            distance = delta;
        }
        return best;
    }

    internal void Join(Face f, Func<Point, Sample?> probe)
    {
        if (floors[f.A] == null || floors[f.B] == null || floors[f.C] == null) return;
        foreach (var hit in floors[f.A])
        {
            var a = hit;
            if (Nearest(floors[f.B], a.Position) is not Sample b ||
                Nearest(floors[f.C], a.Position) is not Sample c ||
                !Connected(b.Position, c.Position)) continue;
            ++Surfaces;
            if (a.Warning == b.Warning && b.Warning == c.Warning)
            {
                Triangle(a.Position, b.Position, c.Position, a.Warning);
                continue;
            }

            // Clip the triangle at changes of warning. Adjacent triangles
            // share each refined crossing, including on a sloping floor.
            if (a.Warning == b.Warning) (a, b, c) = (c, a, b);
            else if (a.Warning == c.Warning) (a, b, c) = (b, c, a);
            var ab = Boundary(a, b, probe);
            var ca = Boundary(c, a, probe);
            if (b.Warning == c.Warning)
            {
                Triangle(a.Position, ab, ca, a.Warning);
                Quad(ab, b.Position, c.Position, ca, b.Warning);
            }
            else
            {
                var bc = Boundary(b, c, probe);
                var center = new Point((ab.X + bc.X + ca.X) / 3, (ab.Y + bc.Y + ca.Y) / 3,
                    (ab.Z + bc.Z + ca.Z) / 3);
                Quad(a.Position, ab, center, ca, a.Warning);
                Quad(b.Position, bc, center, ab, b.Warning);
                Quad(c.Position, ca, center, bc, c.Warning);
            }
        }
    }

    private Point Boundary(Sample a, Sample b, Func<Point, Sample?> probe)
    {
        if (crossings.TryGetValue((b.Position, a.Position), out var known) ||
            crossings.TryGetValue((a.Position, b.Position), out known)) return known;
        var key = (a.Position, b.Position);
        for (int i = 0; i < 2; ++i)
        {
            if (probe(Point.Mid(a.Position, b.Position)) is not Sample mid) break;
            if (mid.Warning == a.Warning) a = mid;
            else if (mid.Warning == b.Warning) b = mid;
            else break;
        }
        return crossings[key] = Point.Mid(a.Position, b.Position);
    }

    private int Index(Point p, Zone zone)
    {
        var v = new Sample(p, zone);
        if (indices.TryGetValue(v, out int i)) return i;
        indices.Add(v, Vertices.Count);
        Vertices.Add(v);
        return Vertices.Count - 1;
    }

    private void Quad(Point a, Point b, Point c, Point d, Zone zone)
    {
        Triangle(a, b, c, zone);
        Triangle(a, c, d, zone);
    }

    private void Triangle(Point a, Point b, Point c, Zone zone)
    {
        if (zone == Zone.Clear) return;
        int u = Index(a, zone), v = Index(b, zone), w = Index(c, zone);
        Triangles.Add(u);
        Triangles.Add(v);
        Triangles.Add(w);
        if (zone == Zone.Edge) return;
        Edge(u, v);
        Edge(v, w);
        Edge(w, u);
    }

    private void Edge(int a, int b)
    {
        if (!perimeter.Remove((b, a))) perimeter.Add((a, b));
    }

    internal void Outline()
    {
        foreach (var (i, j) in perimeter)
        {
            var a = Vertices[i].Position;
            var b = Vertices[j].Position;
            float dx = b.X - a.X, dz = b.Z - a.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < .001f) continue;
            float x = dz * .024f / length, z = -dx * .024f / length;
            Quad(a, b, new Point(b.X + x, b.Y, b.Z + z),
                new Point(a.X + x, a.Y, a.Z + z), Zone.Edge);
        }
    }
}
