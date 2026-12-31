using System;
using System.Collections.Generic;

namespace CKFHardMode;

// The same horizontal position can have several floor surfaces. Keep each
// return separate through triangulation, including returns with no warning.
internal sealed class ConeGrid
{
    internal enum Zone { Clear, Half, Full, Edge, Rim, InnerEdge }
    internal readonly record struct Point(float X, float Y, float Z)
    {
        // Solid floor under an obstacle can carry a scanner arc, but is
        // never evidence of detection. Keep that distinction in snapshots.
        internal bool ProjectionOnly { get; init; }

        internal static Point Mid(Point a, Point b) =>
            new((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
    }

    internal readonly record struct Sample(Point Position, Zone Warning);
    internal readonly record struct Face(int A, int B, int C);
    internal readonly record struct Probe(Func<Point, Point?> Floor, Func<Point, Sample> Classify);

    // Recheck every base column, the floor searches and both sides of each
    // refined transition before skipping triangulation and upload.
    internal sealed class Snapshot
    {
        private readonly List<(int Site, Sample Hit)> samples = new();
        private HashSet<int> stairs;
        internal readonly List<(Point Query, Point? Floor)> Terrain = new();
        internal readonly List<Sample> Ends = new();
        internal readonly List<(Point Query, Sample? Result)> Boundaries = new();

        internal void Capture(ConeGrid grid)
        {
            stairs = grid.stairSites;
            for (int i = 0; i < grid.floors.Count; ++i)
                if (grid.floors[i] is { } hits)
                    foreach (var hit in hits) samples.Add((i, hit));
        }

        internal bool Matches(ConeGrid grid, out string reason)
        {
            reason = null;
            if (stairs == null ? grid.stairSites != null :
                grid.stairSites == null || !stairs.SetEquals(grid.stairSites))
            {
                reason = "stair footprint changed";
                return false;
            }
            int n = 0;
            for (int i = 0; i < grid.floors.Count; ++i)
            {
                if (grid.floors[i] is not { } hits) continue;
                foreach (var hit in hits)
                {
                    if (n == samples.Count) reason = $"extra site={i} hit={hit}";
                    else if (samples[n] != (i, hit)) reason = $"site sample={n} old={samples[n]} new={(i, hit)}";
                    if (reason != null) return false;
                    ++n;
                }
            }
            if (n < samples.Count) reason = $"missing sample={n} old={samples[n]}";
            return n == samples.Count;
        }
    }

    internal readonly Snapshot Checks = new();
    private readonly List<List<Sample>> floors = new();
    private readonly Dictionary<(Point, Point), Point> crossings = new();
    private readonly Dictionary<(Point, int), Sample> limits = new();
    private readonly Dictionary<Sample, int> indices = new();
    private readonly List<int> shared = new();
    private readonly HashSet<(int, int)> perimeter = new();
    private readonly HashSet<(int, int)> coveredSeams = new();
    private readonly HashSet<Point> clippedEnds = new();
    private readonly Dictionary<(int, int), bool> stairLinks = new();
    private HashSet<int> stairSites;
    private int confirmedLinks;
    private bool deviceLayers;
    private const float LayerSeparation = .45f;
    internal readonly List<Point> Sites = new();
    internal readonly List<Face> Faces = new();
    internal List<Sample> Vertices { get; private set; } = new();
    internal readonly List<int> Triangles = new();
    internal int Surfaces { get; private set; }
    internal float Pitch { get; }

    private readonly int refinementSteps;
    private readonly float boundaryTolerance;
    private readonly int rimStart;
    private readonly Point center;
    private readonly bool hasSides;

    internal ConeGrid(Point origin, float yawRadians, float angleDegrees, float range, float inner = 0,
        bool scanner = false)
    {
        if (!(range > 0 && range <= 100 && angleDegrees > 0 && angleDegrees <= 360) ||
            !float.IsFinite(yawRadians) || !(inner >= 0 && inner < range - .002f)) return;

        // The heading comes from Atan2. Only the field of view needs conversion.
        float arc = angleDegrees * (MathF.PI / 180);
        Pitch = MathF.Max(.32f, range * MathF.Sqrt(arc / 2300));
        // A scanner has no fill to carry the outline through a corner.
        // Sample more densely and refine both terrain and warning limits.
        if (scanner) Pitch *= .625f;
        refinementSteps = scanner ? 9 : 7;
        boundaryTolerance = scanner ? .004f : .03f;
        bool circle = angleDegrees == 360;
        center = origin;
        hasSides = !circle;
        int rings = Math.Max(2, (int)MathF.Ceiling((range - inner) / Pitch));
        int previous = 0, priorSteps = 0;
        for (int r = 0; r <= rings; r++)
        {
            // Probe just inside the strict angle and distance limits.
            float radius = inner + (range - .002f - inner) * r / rings;
            int steps = radius == 0 ? 0 : Math.Max(circle ? 8 : 2, (int)MathF.Ceiling(radius * arc / Pitch));
            if (inner > 0) steps = Math.Max(steps, (int)MathF.Ceiling(angleDegrees / 10));
            int current = Sites.Count;
            if (r == rings) rimStart = current;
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
                if (MathF.Abs(hit.Position.Y - p.Y) < LayerSeparation) return false;
        return true;
    }

    internal void Add(int index, Sample hit) => (floors[index] ??= new()).Add(hit);

    // Unit cones ordinarily use independent floor samples. Where a stair
    // overlaps the slab, give its treads the same midpoint checks as cameras.
    internal void MarkStair(int index)
    {
        (stairSites ??= new()).Add(index);
        var column = floors[index];
        if (!deviceLayers && column?.Count > 1)
            column.Sort((a, b) => b.Position.Y.CompareTo(a.Position.Y));
    }

    private bool CheckStairs(int a, int b) => deviceLayers ||
        (stairSites != null && (stairSites.Contains(a) || stairSites.Contains(b)));

    // A device can cover both the staircase and the slab under it. Physics
    // returns the hits in arbitrary order. Resolve close returns from the
    // top down, retaining a warning even if the upper sample was clear.
    internal void AddDeviceColumn(int index, List<Point> column, Func<Point, Sample> classify)
    {
        deviceLayers = true;
        if (column.Count > 1) column.Sort((a, b) => b.Y.CompareTo(a.Y));
        for (int i = 0; i < column.Count;)
        {
            var p = column[i++];
            if (!float.IsFinite(p.Y)) continue;
            // Don't let scenery shift the start of a walkable layer.
            if (p.ProjectionOnly)
            {
                int j = i;
                while (j < column.Count && column[j].ProjectionOnly) ++j;
                if (j < column.Count && p.Y - column[j].Y < LayerSeparation) continue;
            }
            var sample = classify(p);
            float previous = p.Y;
            while (i < column.Count && p.Y - column[i].Y < LayerSeparation)
            {
                var lower = column[i++];
                if (lower.ProjectionOnly || sample.Warning != Zone.Clear || lower.Y == previous) continue;
                previous = lower.Y;
                var candidate = classify(lower);
                if (candidate.Warning != Zone.Clear) sample = candidate;
            }
            Add(index, sample);
        }
    }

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

    // A single edge can cross two risers. Check for the intermediate
    // tread before treating the height change as a break in the floor.
    private bool StairLink(int from, int to, Probe probe)
    {
        var a = floors[from][0];
        var b = floors[to][0];
        float rise = MathF.Abs(a.Position.Y - b.Position.Y);
        if (rise < .2f || rise > .8f) return false;
        var key = from < to ? (from, to) : (to, from);
        if (stairLinks.TryGetValue(key, out bool known)) return known;
        var mid = Point.Mid(a.Position, b.Position);
        var support = probe.Floor(mid);
        Checks.Terrain.Add((mid, support));
        if (support is not Point step || MathF.Abs(step.Y - mid.Y) > .35f * rise)
            return stairLinks[key] = false;
        if (a.Warning != Zone.Clear && b.Warning != Zone.Clear)
        {
            var hit = probe.Classify(step);
            Checks.Ends.Add(hit);
            if (hit.Warning == Zone.Clear) return stairLinks[key] = false;
        }
        ++confirmedLinks;
        return stairLinks[key] = true;
    }

    // A verified stair takes precedence over the slab below it, even if
    // the slab is nearer in height. Make the same decision in both faces.
    private Sample? Neighbor(int from, int to, Point p, Probe probe)
    {
        var hit = Nearest(floors[to], p);
        if (floors[to] == null || !CheckStairs(from, to)) return hit;
        var a = floors[from];
        var b = floors[to];
        if (hit.HasValue && a.Count > 1 && Nearest(a, hit.Value.Position)?.Position != p) hit = null;
        if (p == a[0].Position)
        {
            if (hit?.Position != b[0].Position && StairLink(from, to, probe)) return b[0];
        }
        else if (hit?.Position == b[0].Position && StairLink(from, to, probe)) return null;
        return hit;
    }

    internal void Join(Face f, Probe probe)
    {
        // Flat layers with matching heights have an exact nearest neighbor.
        // Preserve the general search for slopes, ledges and reordered hits.
        var a = floors[f.A];
        var b = floors[f.B];
        var c = floors[f.C];
        if (a != null && a.Count == b?.Count && a.Count == c?.Count)
        {
            int count = a.Count, i = 0;
            while (i < count && a[i].Position.Y == b[i].Position.Y &&
                a[i].Position.Y == c[i].Position.Y) ++i;
            if (i == count)
            {
                for (i = 0; i < count; ++i) Fill(a[i], b[i], c[i], probe);
                return;
            }
        }
        // Start each floor from its first available corner, preserving winding.
        // A missing corner clips this face, not its entire row of triangles.
        int lowerStart = JoinFrom(f.A, f.B, f.C, 0, probe);
        JoinFrom(f.B, f.C, f.A, 1, probe);
        JoinFrom(f.C, f.A, f.B, 2, probe);
        if (lowerStart >= 0 && clippedEnds.Count != 0 && Triangles.Count > lowerStart)
            CheckOverlap(lowerStart, a[0].Position, b[0].Position, c[0].Position);
    }

    // When the slab ends under a stair, clipping the slab can leave a
    // second rim across the middle of a fully warned tread. Check only
    // triangles emitted for this same cell. Never change the fill.
    private void CheckOverlap(int lowerStart, Point p, Point q, Point r)
    {
        double area = Cross(p, q, r);
        if (area >= 0) return;
        bool Under(Point v)
        {
            double x = Cross(q, r, v) / area, y = Cross(r, p, v) / area;
            double depth = x * p.Y + y * q.Y + (1 - x - y) * r.Y - v.Y;
            return depth >= 0 && depth <= .8;
        }
        for (int i = lowerStart; i < Triangles.Count; i += 3)
        {
            for (int j = 0; j < 3; ++j)
            {
                int u = shared[Triangles[i + j]], v = shared[Triangles[i + (j + 1) % 3]];
                if (!perimeter.Contains((u, v))) continue;
                var left = Vertices[u].Position;
                var right = Vertices[v].Position;
                // Both endpoints must come from clipping a floor. A true
                // change in detection on the lower level keeps its stroke.
                if (!clippedEnds.Contains(left) || !clippedEnds.Contains(right)) continue;
                // A midpoint strictly inside the upper triangle excludes
                // the shared sides, including the outer cone boundary.
                var mid = Point.Mid(left, right);
                if (Cross(p, q, mid) / area <= .0001 || Cross(q, r, mid) / area <= .0001 ||
                    Cross(r, p, mid) / area <= .0001) continue;
                if (Under(left) && Under(right)) coveredSeams.Add((u, v));
            }
        }
    }

    private int JoinFrom(int ia, int ib, int ic, int earlier, Probe probe)
    {
        int lowerStart = -1;
        if (floors[ia] == null) return lowerStart;
        foreach (var a in floors[ia])
        {
            var left = Neighbor(ia, ib, a.Position, probe);
            var right = Neighbor(ia, ic, a.Position, probe);
            if (earlier == 1 && right.HasValue || earlier == 2 && (left.HasValue || right.HasValue))
                continue;
            if (left is Sample b && right is Sample c)
            {
                if (Connected(b.Position, c.Position) ||
                    (CheckStairs(ib, ic) && b == floors[ib][0] && c == floors[ic][0] && StairLink(ib, ic, probe)))
                {
                    Fill(a, b, c, probe);
                    // A fully warned top face can be split into several
                    // triangles by the camera's red/yellow transition.
                    if (deviceLayers && earlier == 0 &&
                        a == floors[ia][0] && b == floors[ib][0] && c == floors[ic][0] &&
                        a.Warning != Zone.Clear && b.Warning != Zone.Clear && c.Warning != Zone.Clear)
                        lowerStart = Triangles.Count;
                }
                continue;
            }
            if (left is Sample l) ClipPair(a, l, ic, probe);
            else if (right is Sample r) ClipPair(r, a, ib, probe);
            else if (a.Warning != Zone.Clear)
                Fill(a, Limit(a, ib, probe), Limit(a, ic, probe), probe);
        }
        return lowerStart;
    }

    private void ClipPair(Sample a, Sample b, int missing, Probe probe)
    {
        var ca = Limit(a, missing, probe);
        var cb = Limit(b, missing, probe);
        Fill(a, b, cb, probe);
        Fill(a, cb, ca, probe);
    }

    // Search from a known floor towards empty space. The last supported
    // position is shared by both adjacent faces, even at a vertical drop.
    private Sample Limit(Sample start, int missing, Probe probe)
    {
        var key = (start.Position, missing);
        if (limits.TryGetValue(key, out var known)) return known;
        var inside = start.Position;
        var outside = Sites[missing];
        for (int i = 0; i < refinementSteps; ++i)
        {
            var mid = Point.Mid(inside, outside) with { Y = inside.Y };
            var floor = probe.Floor(mid);
            Checks.Terrain.Add((mid, floor));
            if (floor is Point hit && Connected(start.Position, hit)) inside = hit;
            else outside = mid;
        }
        if (inside == start.Position) return limits[key] = start;
        var end = probe.Classify(inside);
        if (deviceLayers) clippedEnds.Add(end.Position);
        Checks.Ends.Add(end);
        return limits[key] = end;
    }

    private void Fill(Sample a, Sample b, Sample c, Probe probe)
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

    private Point Boundary(Sample a, Sample b, Probe probe)
    {
        if (crossings.TryGetValue((b.Position, a.Position), out var known) ||
            crossings.TryGetValue((a.Position, b.Position), out known)) return known;
        var key = (a.Position, b.Position);
        Point? left = null, right = null;
        for (int i = 0; i < refinementSteps; ++i)
        {
            // Once the interval is narrower than the outline, a further
            // bisection buys less than half a stroke. Keep wall tracing exact.
            float dx = a.Position.X - b.Position.X, dz = a.Position.Z - b.Position.Z;
            if (dx * dx + dz * dz <= boundaryTolerance * boundaryTolerance) break;
            var query = Point.Mid(a.Position, b.Position);
            Sample? hit = probe.Floor(query) is Point p ? probe.Classify(p) : null;
            if (hit is Sample mid && mid.Warning == a.Warning) { a = mid; left = query; }
            else if (hit is Sample other && other.Warning == b.Warning) { b = other; right = query; }
            else
            {
                // A gap or a third color also determines where the search stops.
                Checks.Boundaries.Add((query, hit));
                break;
            }
        }
        if (left.HasValue) Checks.Boundaries.Add((left.Value, a));
        if (right.HasValue) Checks.Boundaries.Add((right.Value, b));
        var crossing = Point.Mid(a.Position, b.Position);
        // Splitting a clipped slab edge between two warning colors keeps
        // both halves on that edge. Never tag a change to clear space.
        if (deviceLayers && a.Warning != Zone.Clear && b.Warning != Zone.Clear &&
            clippedEnds.Contains(key.Item1) && clippedEnds.Contains(key.Item2))
            clippedEnds.Add(crossing);
        return crossings[key] = crossing;
    }

    private int Index(Point p, Zone zone)
    {
        var v = new Sample(p, zone);
        if (indices.TryGetValue(v, out int i)) return i;
        if (zone is Zone.Full or Zone.Half)
        {
            // Two fill colors need separate render vertices at one position.
            // Share their first index for edge cancellation and outline joins.
            var other = zone == Zone.Half ? Zone.Full : Zone.Half;
            shared.Add(indices.TryGetValue(new Sample(p, other), out int twin) ? twin : Vertices.Count);
        }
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
        Edge(shared[u], shared[v]);
        Edge(shared[v], shared[w]);
        Edge(shared[w], shared[u]);
    }

    private void Edge(int a, int b)
    {
        if (!perimeter.Remove((b, a))) perimeter.Add((a, b));
    }

    // Clip scanners to the movement surface by default. Bridge an entire
    // small prop only if its walkable neighbors all warn on this same floor.
    // Never grow the next bridge from a previously interpolated warning.
    internal int BridgeScannerGaps()
    {
        List<int>[] neighbors = null;
        for (int i = 0; i < floors.Count; ++i)
            if (floors[i] != null && floors[i].Exists(s => s.Position.ProjectionOnly))
            {
                neighbors ??= new List<int>[floors.Count];
                neighbors[i] = new(6);
            }
        if (neighbors == null) return 0;
        void Link(int i, int j)
        {
            // Interior edges occur in both directions. The outer ring
            // occurs only once, including its wraparound edge.
            neighbors[i]?.Add(j);
            if (i >= rimStart && j >= rimStart) neighbors[j]?.Add(i);
        }
        foreach (var (a, b, c) in Faces)
        {
            Link(a, b); Link(b, c); Link(c, a);
        }

        const float maxRise = .12f;
        float radius = Distance(Sites[0], Sites[rimStart]);
        float maxSpan = MathF.Min(4.1f, .45f * radius);
        float maxDepth = MathF.Min(2.5f, .30f * radius);
        static float Distance(Point a, Point b)
        {
            float x = a.X - b.X, z = a.Z - b.Z;
            return MathF.Sqrt(x * x + z * z);
        }
        var seen = new HashSet<Point>();
        var bridge = new HashSet<Point>();
        var patch = new List<(int Site, Point P)>();
        var border = new HashSet<Point>();
        int filled = 0;
        for (int site = 0; site < floors.Count; ++site)
        {
            if (neighbors[site] == null) continue;
            foreach (var start in floors[site])
            {
                var first = start.Position;
                if (!first.ProjectionOnly || !seen.Add(first)) continue;
                patch.Clear();
                border.Clear();
                patch.Add((site, first));
                bool eligible = true, onRim = false;
                float depth = 0;
                float low = first.Y, high = first.Y;
                for (int k = 0; k < patch.Count; ++k)
                {
                    var (i, p) = patch[k];
                    onRim |= i >= rimStart;
                    depth = MathF.Max(depth, radius - Distance(Sites[0], p));
                    // Reject long walls even when only one sample thick.
                    for (int n = 0; eligible && n < k; ++n)
                        if (Distance(p, patch[n].P) > maxSpan) eligible = false;
                    foreach (int j in neighbors[i])
                    {
                        if (Nearest(floors[j], p) is not Sample hit) { eligible = false; continue; }
                        var q = hit.Position;
                        low = MathF.Min(low, q.Y);
                        high = MathF.Max(high, q.Y);
                        if (high - low > maxRise) eligible = false;
                        if (q.ProjectionOnly)
                        {
                            if (seen.Add(q)) patch.Add((j, q));
                        }
                        else if (hit.Warning == Zone.Full) border.Add(q);
                        else eligible = false;
                    }
                }
                if (!eligible || border.Count < 3 || (onRim && depth > maxDepth)) continue;
                foreach (var entry in patch) bridge.Add(entry.P);
                ++filled;
            }
        }
        for (int i = 0; i < neighbors.Length; ++i)
        {
            if (neighbors[i] == null) continue;
            var column = floors[i];
            for (int j = column.Count - 1; j >= 0; --j)
            {
                var p = column[j].Position;
                if (!p.ProjectionOnly) continue;
                if (bridge.Contains(p)) column[j] = new Sample(p, Zone.Full);
                else column.RemoveAt(j);
            }
            if (column.Count == 0) floors[i] = null;
        }
        return filled;
    }

    // In X/Z the filled faces wind clockwise. Only a counterclockwise
    // perimeter can enclose a gap. Walk by surface vertex ID so a different
    // floor cannot close a loop, even directly above the same coordinates.
    internal int FillStairGaps() => FillStairGaps(out _);

    internal int FillStairGaps(out string details) =>
        PreparePerimeter(fillStairs: true, outerOnly: false, out details);

    internal int PreparePerimeter(bool fillStairs, bool outerOnly, out string details)
    {
        var next = new Dictionary<int, List<int>>(perimeter.Count);
        foreach (var (a, b) in perimeter)
        {
            if (!next.TryGetValue(a, out var exits)) next.Add(a, exits = new(1));
            exits.Add(b);
        }
        // A tread can have a level rim even when the adjoining faces rise.
        var rises = new HashSet<int>();
        for (int i = 0; fillStairs && i < Triangles.Count; i += 3)
        {
            int a = shared[Triangles[i]], b = shared[Triangles[i+1]], c = shared[Triangles[i+2]];
            float x = Vertices[a].Position.Y, y = Vertices[b].Position.Y, z = Vertices[c].Position.Y;
            if (MathF.Max(x, MathF.Max(y,z)) - MathF.Min(x, MathF.Min(y,z)) < .08f) continue;
            rises.Add(a); rises.Add(b); rises.Add(c);
        }
        var seen = new HashSet<(int, int)>();
        var rim = new HashSet<int>();
        var loop = new List<int>();
        var caps = new List<Face>();
        var interior = new List<(int, int)>();
        int filled = 0, open = 0, large = 0, flat = 0, islands = 0, failed = 0;
        foreach (var start in perimeter)
        {
            if (seen.Contains(start)) continue;
            loop.Clear();
            rim.Clear();
            var edge = start;
            while (seen.Add(edge))
            {
                var (from, to) = edge;
                loop.Add(from);
                rim.Add(from);
                if (!next.TryGetValue(to, out var exits)) break;
                // Keep the empty face on the left at a shared corner. Two
                // gaps touching at one sample still have independent rims.
                int best = exits[0];
                if (exits.Count > 1)
                {
                    var p = Vertices[from].Position;
                    var q = Vertices[to].Position;
                    double turn = double.NegativeInfinity;
                    foreach (int k in exits)
                    {
                        var r = Vertices[k].Position;
                        double angle = Math.Atan2(Cross(p,q,r), (q.X-p.X)*(r.X-q.X) + (q.Z-p.Z)*(r.Z-q.Z));
                        if (angle > turn) { turn = angle; best = k; }
                    }
                }
                edge = (to, best);
            }
            if (edge != start || loop.Count < 3 || loop.Count != rim.Count) { ++open; continue; }
            var origin = Vertices[loop[0]].Position;
            float left = origin.X, right = left, low = origin.Y, high = low, back = origin.Z, front = back;
            double area2 = 0;
            for (int i = 0; i < loop.Count; ++i)
            {
                var p = Vertices[loop[i]].Position;
                var q = Vertices[loop[(i + 1) % loop.Count]].Position;
                area2 += Cross(origin, p, q);
                left = MathF.Min(left, p.X); right = MathF.Max(right, p.X);
                back = MathF.Min(back, p.Z); front = MathF.Max(front, p.Z);
                low = MathF.Min(low, p.Y); high = MathF.Max(high, p.Y);
            }
            if (area2 <= 0) continue;
            // A closed hole keeps its fill boundary without a bright strip.
            // Open cuts and disconnected visible islands wind the other way.
            // Scanners rely on the strip alone to show an opening.
            if (outerOnly)
                for (int i = 0; i < loop.Count; ++i)
                    interior.Add((loop[i], loop[(i + 1) % loop.Count]));
            if (!fillStairs) continue;
            if (area2 > 2.5 || right - left > 4.5f || front - back > 4.5f ||
                high - low > 1.35f || loop.Count > 160) { ++large; continue; }
            if (high - low < .08f && !rim.Overlaps(rises)) { ++flat; continue; }

            // Don't cover an island or a second contour inside this gap.
            bool nested = false;
            foreach (var (a, _) in perimeter)
            {
                var p = Vertices[a].Position;
                if (p.X < left || p.X > right || p.Z < back || p.Z > front ||
                    p.Y < low - .4f || p.Y > high + .4f || rim.Contains(a)) continue;
                // Adjacent stair gaps often have overlapping bounding boxes.
                var u = origin;
                for (int i = 1; i <= loop.Count; ++i)
                {
                    var v = Vertices[loop[i % loop.Count]].Position;
                    if ((u.Z > p.Z) != (v.Z > p.Z) &&
                        (Cross(u,v,p) > 0) == (v.Z > u.Z)) nested = !nested;
                    u = v;
                }
                if (nested) break;
            }
            if (nested) { ++islands; continue; }
            int before = caps.Count;
            if (!TriangulateGap(loop, caps))
            {
                caps.RemoveRange(before, caps.Count - before);
                ++failed;
                continue;
            }
            ++filled;
        }
        // Only complete caps, after traversing the original perimeter.
        foreach (var (a, b, c) in caps)
        {
            Triangles.Add(a); Triangles.Add(b); Triangles.Add(c);
            Edge(a, b); Edge(b, c); Edge(c, a);
        }
        int beforeSeams = perimeter.Count;
        perimeter.ExceptWith(coveredSeams);
        details = $"stairLinks={confirmedLinks}/{stairLinks.Count} coveredSeams={beforeSeams - perimeter.Count} openOrComplex={open} large={large} flat={flat} islands={islands} triangulationFailed={failed}";
        perimeter.ExceptWith(interior);
        return filled;
    }

    private static double Cross(Point a, Point b, Point c) =>
        (double)(b.X - a.X) * (c.Z - a.Z) - (double)(b.Z - a.Z) * (c.X - a.X);

    // Clip ears rather than fanning from a center which could lie outside
    // a concave gap. Reject degenerate rings without changing the mesh.
    private bool TriangulateGap(List<int> loop, List<Face> caps)
    {
        while (loop.Count >= 3)
        {
            int n = loop.Count;
            for (int i = 0; i < n; ++i)
            {
                int a = loop[(i + n - 1) % n], b = loop[i], c = loop[(i + 1) % n];
                var p = Vertices[a].Position;
                var q = Vertices[b].Position;
                var r = Vertices[c].Position;
                if (Cross(p, q, r) <= 0) continue;
                bool inside = false;
                foreach (int k in loop)
                {
                    if (k == a || k == b || k == c) continue;
                    var v = Vertices[k].Position;
                    if (Cross(p, q, v) < 0 || Cross(q, r, v) < 0 || Cross(r, p, v) < 0) continue;
                    inside = true;
                    break;
                }
                if (inside) continue;
                caps.Add(new Face(c, b, a));
                loop.RemoveAt(i);
                break;
            }
            if (loop.Count == n) return false;
        }
        return true;
    }

    internal void Outline(float ringWidth = 0)
    {
        foreach (var _ in Outline(ringWidth, null)) { }
    }

    internal const float RimFraction = .6f;

    internal IEnumerable<int> Outline(float ringWidth, Func<Point, Point?> floor,
        float edgeWidth = .03f, float sideAngle = 0)
    {
        // For a scanner the filled faces only establish the perimeter. Keep
        // their positions for tracing, but upload just the boundary strips.
        var surface = Vertices;
        float width = ringWidth > 0 ? ringWidth : edgeWidth;
        if (ringWidth > 0)
        {
            Vertices = new List<Sample>(perimeter.Count * 3);
            indices.Clear();
            Triangles.Clear();
        }
        // The two sector sides have angular thickness. Use the actual outer
        // samples as rays so the grid's small inset from the FOV is respected.
        // Visibility cuts and arcs keep the projector's radial thickness.
        float sideScale = hasSides && sideAngle > 0 ? MathF.Tan(sideAngle * (MathF.PI / 180)) : 0;
        bool OnRay(Point a, Point b, Point tip)
        {
            float x = tip.X - center.X, z = tip.Z - center.Z;
            float epsilon = .0001f * (MathF.Abs(x) + MathF.Abs(z));
            return MathF.Abs((a.X - center.X) * z - (a.Z - center.Z) * x) <= epsilon &&
                   MathF.Abs((b.X - center.X) * z - (b.Z - center.Z) * x) <= epsilon;
        }
        // Share inset corners. Independent rectangular strips leave notches
        // and overlapping bright tips wherever a contour turns.
        var normals = new (float X, float Z, float OffsetX, float OffsetZ, bool Used)[surface.Count];
        void Accumulate(int index, float x, float z, bool side)
        {
            float distance = width;
            if (side)
            {
                var p = surface[index].Position;
                float dx = p.X - center.X, dz = p.Z - center.Z;
                distance = MathF.Sqrt(dx * dx + dz * dz) * sideScale;
            }
            normals[index].X += x;
            normals[index].Z += z;
            normals[index].OffsetX += x * distance;
            normals[index].OffsetZ += z * distance;
            normals[index].Used = true;
        }
        Point Inset(int index)
        {
            var p = surface[index].Position;
            var n = normals[index];
            float scale = 2 / MathF.Max(1, n.X * n.X + n.Z * n.Z);
            return new Point(p.X + n.OffsetX * scale, p.Y, p.Z + n.OffsetZ * scale);
        }
        foreach (var (i, j) in perimeter)
        {
            var a = surface[i].Position;
            var b = surface[j].Position;
            float dx = b.X - a.X, dz = b.Z - a.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < .00001f) continue;
            bool side = sideScale > 0 && (OnRay(a, b, Sites[rimStart]) || OnRay(a, b, Sites[^1]));
            Accumulate(i, dz / length, -dx / length, side);
            Accumulate(j, dz / length, -dx / length, side);
        }
        void Strip(int a, int b, int c, int d)
        {
            Triangles.Add(a); Triangles.Add(b); Triangles.Add(c);
            Triangles.Add(a); Triangles.Add(c); Triangles.Add(d);
        }
        // Project both sides of the fade onto the same slope as the edge.
        // Shorten a strip at a tight corner instead of projecting it across
        // the next wall. Adjacent strips share the projected vertices.
        var corners = ringWidth > 0 ? new Dictionary<int, (int Rim, int Inner)>(perimeter.Count) : null;
        Point Fit(Point origin, Point target)
        {
            if (floor == null) return target;
            for (int k = 0; k < 4; ++k)
            {
                // Only the band at an approved bridge can lie on blocked floor.
                target = target with { ProjectionOnly = origin.ProjectionOnly };
                var hit = floor(target);
                Checks.Terrain.Add((target, hit));
                if (hit is Point p && Connected(origin, p)) return p;
                target = Point.Mid(origin, target);
            }
            return origin;
        }
        (int Rim, int Inner) Corner(int index)
        {
            if (corners.TryGetValue(index, out var pair)) return pair;
            var p = surface[index].Position;
            var inner = Fit(p, Inset(index));
            var rim = Fit(p, new Point(p.X + RimFraction * (inner.X - p.X), p.Y, p.Z + RimFraction * (inner.Z - p.Z)));
            return corners[index] = (Index(rim, Zone.Rim), Index(inner, Zone.InnerEdge));
        }
        foreach (var (i, j) in perimeter)
        {
            if (!normals[i].Used || !normals[j].Used) continue;
            int a = Index(surface[i].Position, Zone.Edge);
            int b = Index(surface[j].Position, Zone.Edge);
            if (ringWidth > 0)
            {
                var left = Corner(i);
                var right = Corner(j);
                Strip(a, b, right.Rim, left.Rim);
                Strip(left.Rim, right.Rim, right.Inner, left.Inner);
                yield return 0;
            }
            else Strip(a, b, Index(Inset(j), Zone.Edge), Index(Inset(i), Zone.Edge));
        }
    }
}
