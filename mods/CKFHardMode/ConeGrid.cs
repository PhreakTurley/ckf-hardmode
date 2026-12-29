using System;
using System.Collections.Generic;

namespace CKFHardMode;

// Candidate positions only. The detector decides whether a snapped point warns.
internal static class ConeGrid
{
    internal readonly record struct Column(float X, float Z);
    internal const float SearchRadius = 1.35f;

    internal static IEnumerable<Column> Columns(float yawDegrees, float angle, float range)
    {
        if (!float.IsFinite(yawDegrees) || !(angle > 0 && angle <= 360) ||
            !(range > 0 && range <= 100)) yield break;

        const float rad = MathF.PI / 180;
        float arc = angle * rad;
        // Bound the number of columns even for wide or long cones.
        float spacing = MathF.Max(.62f, range * MathF.Sqrt(arc / 900));
        int rings = Math.Max(1, (int)MathF.Ceiling(range / spacing));
        // Interleave rings so the first frames cover near and far ground.
        foreach (int first in new[] { 0, 2, 1, 3 })
        for (int ring = first; ring < rings; ring += 4)
        {
            float radius = range * (ring + .5f) / rings;
            int steps = Math.Max(1, (int)MathF.Ceiling(arc * radius / spacing));
            for (int i = 0; i < steps; ++i)
            {
                float a = yawDegrees * rad + arc * ((i + .5f) / steps - .5f);
                yield return new Column(radius * MathF.Sin(a), radius * MathF.Cos(a));
            }
        }
    }

    // Search above AND below each column, including when the first floor hit
    // is walkable. A balcony and the street below it can both need a mark.
    internal static IEnumerable<float> Levels(float range)
    {
        yield return 0;
        const float stride = 2.5f;
        for (float y = stride; y - stride / 2 < range; y += stride)
        {
            yield return y;
            yield return -y;
        }
    }

    internal static bool Accept(float dx, float dz, float y, List<float> seen)
    {
        // SamplePosition can snap horizontally across a gap to a nearby ledge.
        if (!float.IsFinite(y) || !(dx * dx + dz * dz <= .3f * .3f)) return false;
        foreach (float previous in seen)
            if (MathF.Abs(previous - y) < .5f) return false;
        seen.Add(y);
        return true;
    }
}
