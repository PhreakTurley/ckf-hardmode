using System;
using System.Collections.Generic;

namespace CKFHardMode;

// The same horizontal position can have several floor surfaces. Keep each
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
    private readonly Dictionary<(Point, int), Sample> limits = new();
    private readonly Dictionary<Sample, int> indices = new();
    private readonly HashSet<(Point, Point)> perimeter = new();
    internal readonly List<Point> Sites = new();
    internal readonly List<Face> Faces = new();
    internal readonly List<Sample> Vertices = new();
    internal readonly List<int> Triangles = new();
    internal int Surfaces { get; private set; }
    internal float Pitch { get; }

    internal ConeGrid(Point origin, float yawRadians, float angleDegrees, float range, float inner = 0)
    {
        if (!(range > 0 && range <= 100 && angleDegrees > 0 && angleDegrees <= 360) ||
            !float.IsFinite(yawRadians) || !(inner >= 0 && inner < range - .002f)) return;

        // The heading comes from Atan2. Only the field of view needs conversion.
        float arc = angleDegrees * (MathF.PI / 180);
        Pitch = MathF.Max(.32f, range * MathF.Sqrt(arc / 2300));
        bool circle = angleDegrees == 360;
        int rings = Math.Max(2, (int)MathF.Ceiling((range - inner) / Pitch));
        int previous = 0, priorSteps = 0;
        for (int r = 0; r <= rings; r++)
        {
            // Probe just inside the strict angle and distance limits.
            float radius = inner + (range - .002f - inner) * r / rings;
            int steps = radius == 0 ? 0 : Math.Max(circle ? 8 : 2, (int)MathF.Ceiling(radius * arc / Pitch));
            if (inner > 0) steps = Math.Max(steps, (int)MathF.Ceiling(angleDegrees / 10));
            int current = Sites.Count;
            for (int i = 0; i <= steps && !(circle && steps > 0 && i == steps); ++i)
            {
                float a = yawRadians +
                    (i / (float)Math.Max(steps, 1) - .5f) * arc * (circle ? 1 : .9999f);
                Sites.Add(new Point(origin.X + radius * MathF.Sin(a), origin.Y,
                    origin.Z + radius * MathF.Cos(a)));
                floors.Add(null);
            }
            // Merge the two angular sequences to join rings without cracks.
            // A scanner circle wraps back onto the same vertices. A cone
            // with a short radius begins with a ring instead of a center fan.
            int Site(int start, int i, int n) => start + (circle && i == n ? 0 : i);
            int inside = 0, outer = 0;
            while (r > 0 && (inside < priorSteps || outer < steps))
            {
                int a = Site(previous, inside, priorSteps), b = Site(current, outer, steps);
                int c = outer == steps || (inside + 1) * steps < (outer + 1) * priorSteps
                    ? Site(previous, ++inside, priorSteps) : Site(current, ++outer, steps);
                Faces.Add(new Face(a, b, c));
            }
            previous = current;
            priorSteps = steps;
        }
    }

    internal bool Accept(int index, Point p)
    {
        if (!float.IsFinite(p.Y)) return false;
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
        if (hits == null) return null;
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
        // Start each floor from its first available corner, preserving winding.
        // A missing corner clips this face, not its entire row of triangles.
        JoinFrom(f.A, f.B, f.C, 0, probe);
        JoinFrom(f.B, f.C, f.A, 1, probe);
        JoinFrom(f.C, f.A, f.B, 2, probe);
    }

    private void JoinFrom(int ia, int ib, int ic, int earlier, Func<Point, Sample?> probe)
    {
        if (floors[ia] == null) return;
        foreach (var a in floors[ia])
        {
            var left = Nearest(floors[ib], a.Position);
            var right = Nearest(floors[ic], a.Position);
            if (earlier == 1 && right.HasValue || earlier == 2 && (left.HasValue || right.HasValue))
                continue;
            if (left is Sample b && right is Sample c)
            {
                if (Connected(b.Position, c.Position)) Fill(a, b, c, probe);
                continue;
            }
            if (left is Sample l) ClipPair(a, l, ic, probe);
            else if (right is Sample r) ClipPair(r, a, ib, probe);
            else if (a.Warning != Zone.Clear)
                Fill(a, Limit(a, ib, probe), Limit(a, ic, probe), probe);
        }
    }

    private void ClipPair(Sample a, Sample b, int missing, Func<Point, Sample?> probe)
    {
        var ca = Limit(a, missing, probe);
        var cb = Limit(b, missing, probe);
        Fill(a, b, cb, probe);
        Fill(a, cb, ca, probe);
    }

    // Search from a known floor towards empty space. The last supported
    // position is shared by both adjacent faces, even at a vertical drop.
    private Sample Limit(Sample start, int missing, Func<Point, Sample?> probe)
    {
        var key = (start.Position, missing);
        if (limits.TryGetValue(key, out var known)) return known;
        var inside = start;
        var outside = Sites[missing];
        for (int i = 0; i < 7; ++i)
        {
            var mid = Point.Mid(inside.Position, outside) with { Y = inside.Position.Y };
            if (probe(mid) is Sample hit && Connected(start.Position, hit.Position)) inside = hit;
            else outside = mid;
        }
        return limits[key] = inside;
    }

    private void Fill(Sample a, Sample b, Sample c, Func<Point, Sample?> probe)
    {
        if (a.Position == b.Position || a.Position == c.Position || b.Position == c.Position) return;
        ++Surfaces;
        if (a.Warning == b.Warning && b.Warning == c.Warning)
        {
            Triangle(a.Position, b.Position, c.Position, a.Warning);
            return;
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

    private Point Boundary(Sample a, Sample b, Func<Point, Sample?> probe)
    {
        if (crossings.TryGetValue((b.Position, a.Position), out var known) ||
            crossings.TryGetValue((a.Position, b.Position), out known)) return known;
        var key = (a.Position, b.Position);
        for (int i = 0; i < 7; ++i)
        {
            // Once the interval is narrower than the outline, a further
            // bisection buys less than half a stroke. Keep wall tracing exact.
            float dx = a.Position.X - b.Position.X, dz = a.Position.Z - b.Position.Z;
            if (dx * dx + dz * dz <= .03f * .03f ||
                probe(Point.Mid(a.Position, b.Position)) is not Sample mid) break;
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
        // Color transitions duplicate render vertices. Cancel by position so
        // the red and yellow faces share a single unoutlined boundary.
        Edge(a, b);
        Edge(b, c);
        Edge(c, a);
    }

    private void Edge(Point a, Point b)
    {
        if (!perimeter.Remove((b, a))) perimeter.Add((a, b));
    }

    internal void Outline()
    {
        // Share inset corners. Independent rectangular strips leave notches
        // and overlapping bright tips wherever a contour turns.
        var normals = new Dictionary<Point, (float X, float Z)>();
        void Accumulate(Point index, float x, float z)
        {
            normals.TryGetValue(index, out var n);
            normals[index] = (n.X + x, n.Z + z);
        }
        Point Inset(Point p)
        {
            var n = normals[p];
            float scale = .036f / MathF.Max(1, n.X * n.X + n.Z * n.Z);
            return new Point(p.X + n.X * scale, p.Y, p.Z + n.Z * scale);
        }
        foreach (var (a, b) in perimeter)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < .00001f) continue;
            Accumulate(a, dz / length, -dx / length);
            Accumulate(b, dz / length, -dx / length);
        }
        foreach (var (i, j) in perimeter)
            if (normals.ContainsKey(i) && normals.ContainsKey(j))
                Quad(i, j, Inset(j), Inset(i), Zone.Edge);
    }
}
