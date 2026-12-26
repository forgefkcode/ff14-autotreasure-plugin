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

    // a point off to one side of a long flight, a bit higher than both ends; null = too short for a bend
    public static Vector3? SidePoint(Vector3 from, Vector3 to, Random rng)
    {
        var d = new Vector2(to.X - from.X, to.Z - from.Z);
        var len = d.Length();
        if (len < 90)
            return null;
        float R(float a, float b) => a + (b - a) * rng.NextSingle();
        d /= len;
        var off = Math.Min(len * R(0.05f, 0.13f), 60) * (rng.Next(2) == 0 ? 1 : -1);
        var at = len * R(0.35f, 0.65f);
        return new(from.X + d.X * at - d.Y * off, Math.Max(from.Y, to.Y) + R(25, 55), from.Z + d.Y * at + d.X * off);
    }

    // where the climb after taking off ends, on the way to the side point: short, so vnavmesh finds the way there at once
    public static Vector3 Climb(Vector3 from, Vector3 side, Random rng)
    {
        float R(float a, float b) => a + (b - a) * rng.NextSingle();
        var d = Vector2.Normalize(new(side.X - from.X, side.Z - from.Z)) * R(25, 45);
        return new(from.X + d.X, from.Y + Math.Min(R(28, 45), side.Y - from.Y), from.Z + d.Y);
    }

    // A walk along the path that sways to the sides by up to about a yalm. Points that would leave the ground, or whose way to
    // the next point would, stay where they were, so the worst case is the path itself.
    public static List<Vector3> Bend(IReadOnlyList<Vector3> path, Nearest nearest, Random rng)
    {
        float R(float a, float b) => a + (b - a) * rng.NextSingle();
        var plain = new List<Vector3> { path[0] };
        foreach (var p in path.Skip(1))
        {
            var a = plain[^1];
            var len = Flat(a, p);
            if (len < 0.3f)
                continue;
            var parts = Math.Max(1, (int)MathF.Round(len / 3));
            for (var i = 1; i <= parts; i++)
                plain.Add(Vector3.Lerp(a, p, i / (float)parts));
        }
        var total = Length(plain);
        if (plain.Count < 3 || total < 4)
            return [.. plain];

        var (size, wave, phase) = (Math.Min(R(0.5f, 1.4f), total * 0.08f), R(14, 30), R(0, MathF.Tau));
        var bent = new List<Vector3>(plain);
        var at = 0f;
        for (var i = 1; i < plain.Count - 1; i++)
        {
            at += Vector3.Distance(plain[i - 1], plain[i]);
            var d = new Vector2(plain[i + 1].X - plain[i - 1].X, plain[i + 1].Z - plain[i - 1].Z);
            if (d.Length() < 0.1f)
                continue;
            d = Vector2.Normalize(d);
            var off = size * MathF.Sin(MathF.Tau * at / wave + phase) * MathF.Sin(MathF.PI * at / total);
            var want = new Vector3(plain[i].X - d.Y * off, plain[i].Y, plain[i].Z + d.X * off);
            if (OnGround(want, nearest) is { } p)
                bent[i] = p;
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
