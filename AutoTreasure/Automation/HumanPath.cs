namespace AutoTreasure.Automation;

// Geometry for Runner.Human.cs, without any game calls.
public static class HumanPath
{
    // the nearest walkable point to a point within a half extent (sideways, up and down); null = none
    public delegate Vector3? Nearest(Vector3 p, float xz, float y);

    public static float Length(IReadOnlyList<Vector3> path)
    {
        var sum = 0f;
        for (var i = 1; i < path.Count; i++)
            sum += Vector3.Distance(path[i - 1], path[i]);
        return sum;
    }

    // vnavmesh repeats points, at least the last one
    public static List<Vector3> WithoutRepeats(IReadOnlyList<Vector3> path)
    {
        var list = new List<Vector3> { path[0] };
        foreach (var p in path.Skip(1))
            if (Vector3.Distance(list[^1], p) > 0.05f)
                list.Add(p);
        return list;
    }

    // the highest ground on the straight line between two points
    public static float Top(Vector3 from, Vector3 to, Func<float, float, float?> floor)
    {
        var top = Math.Max(from.Y, to.Y);
        var len = Flat(from, to);
        for (var s = 20f; s < len; s += 20)
        {
            var p = Vector3.Lerp(from, to, s / len);
            top = Math.Max(top, floor(p.X, p.Z) ?? top);
        }
        return top;
    }

    public const float FlightMin = 60; // shorter ones just go there

    // A flight the way players do it: climb while moving off, cruise above everything, glide down to the landing place. These
    // are the ends of the cruise. vnavmesh finds all three parts within a fraction of a second, unlike one long path close to
    // the ground. Later tries vary more, for a start or landing place with something above it.
    public static (Vector3 Up, Vector3 Down) Cruise(Vector3 from, Vector3 to, float top, int tries, Random rng)
    {
        float R(float a, float b) => a + (b - a) * rng.NextSingle();
        var len = Flat(from, to);
        var turn = MathF.Atan2(to.X - from.X, to.Z - from.Z);
        var high = top + Math.Min(R(18, 34) + tries * R(-2, 8), len * 0.25f);
        var wide = 0.15f + tries * 0.2f;
        Vector3 At(Vector3 p, float angle, float dist) => new(p.X + MathF.Sin(angle) * dist, high, p.Z + MathF.Cos(angle) * dist);
        return (At(from, turn + R(-wide, wide), Math.Clamp((high - from.Y) * R(0.7f, 1.2f), 6, len * 0.35f)),
            At(to, turn + MathF.PI + R(-wide, wide), Math.Clamp((high - to.Y) * R(0.9f, 1.5f), 6, len * 0.4f)));
    }

    // A turn instead of the corner between two paths: where it starts and ends, and the points on it
    public static (Vector3 Start, Vector3 End, List<Vector3> Curve)? Turn(IReadOnlyList<Vector3> before, IReadOnlyList<Vector3> after)
    {
        if (before.Count < 2 || after.Count < 2)
            return null;
        var (a, c, b) = (before[^2], before[^1], after[1]);
        var r = Math.Min(14, 0.45f * Math.Min(Vector3.Distance(a, c), Vector3.Distance(c, b)));
        if (r < 2)
            return null;
        var (s, e) = (c + Vector3.Normalize(a - c) * r, c + Vector3.Normalize(b - c) * r);
        var curve = new List<Vector3>();
        for (var i = 0; i <= 5; i++)
        {
            var t = i / 5f;
            curve.Add((1 - t) * (1 - t) * s + 2 * t * (1 - t) * c + t * t * e);
        }
        return (s, e, curve);
    }

    // A walk along the path the way somebody steers it: corners cut round instead of turning on the spot, and longer stretches
    // bowed a little to one side (no swaying). Points that would leave the ground, or whose way to the next point would, stay
    // where they were, so the worst case is the path itself.
    public static List<Vector3> Steer(IReadOnlyList<Vector3> path, Nearest nearest, Random rng)
    {
        var plain = new List<Vector3> { path[0] };
        foreach (var p in path.Skip(1))
        {
            var a = plain[^1];
            var len = Flat(a, p);
            if (len < 0.3f)
                continue;
            var parts = Math.Max(1, (int)MathF.Round(len / 1.5f));
            for (var i = 1; i <= parts; i++)
                plain.Add(Vector3.Lerp(a, p, i / (float)parts));
        }
        var total = Length(plain);
        if (plain.Count < 4)
            return [.. plain];

        var bow = Math.Min(0.8f, total * 0.03f) * (rng.NextSingle() * 2 - 1);
        var bent = new List<Vector3>(plain);
        var at = 0f;
        for (var i = 1; i < plain.Count - 1; i++)
        {
            at += Vector3.Distance(plain[i - 1], plain[i]);
            // the average around a point rounds the corners; less of it where there is no room
            for (var n = Math.Min(3, Math.Min(i, plain.Count - 1 - i)); n > 0; n--)
            {
                var sum = Vector3.Zero;
                for (var k = i - n; k <= i + n; k++)
                    sum += plain[k];
                var want = sum / (2 * n + 1);
                var d = new Vector2(plain[i + n].X - plain[i - n].X, plain[i + n].Z - plain[i - n].Z);
                if (d.Length() > 0.1f)
                {
                    d = Vector2.Normalize(d) * (bow * MathF.Sin(MathF.PI * at / total));
                    want += new Vector3(-d.Y, 0, d.X);
                }
                if (OnGround(want, nearest) is not { } p)
                    continue;
                bent[i] = p;
                break;
            }
        }
        // take back what does not work; the way to a point that went back is checked again
        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = 1; i < bent.Count; i++)
            {
                if (bent[i - 1] == plain[i - 1] && bent[i] == plain[i] || Walkable(bent[i - 1], bent[i], nearest))
                    continue;
                (bent[i - 1], bent[i]) = (plain[i - 1], plain[i]);
                changed = true;
            }
        }
        return bent;
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    private static Vector3? OnGround(Vector3 p, Nearest nearest) =>
        nearest(p, 0.5f, 2.5f) is { } q && Flat(p, q) < 0.15f ? q : null;

    private static bool Walkable(Vector3 a, Vector3 b, Nearest nearest)
    {
        var n = Math.Max(1, (int)MathF.Ceiling(Flat(a, b) / 0.7f));
        var y = a.Y;
        for (var i = 1; i < n; i++)
        {
            var p = Vector3.Lerp(a, b, i / (float)n);
            if (OnGround(p with { Y = y }, nearest) is not { } q || Math.Abs(q.Y - y) > 1.2f)
                return false;
            y = q.Y;
        }
        return Math.Abs(b.Y - y) <= 1.2f;
    }
}
