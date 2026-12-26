namespace AutoTreasure.Automation;

// Walking like a person outside the vaults (setting HumanMove). Without it the character flies to the exact spot, stops,
// walks to its centre and acts, the same every time. With it:
//   - the flight bends to one side and lands somewhere around the spot, now and then right on it
//   - walks bend a little and end at a different distance each time, as soon as things are in reach
//   - pauses before pressing something have no fixed length
// Every path comes from vnavmesh and is only bent where the ground allows it (HumanPath). When any of this does not work
// out, the steps fall back to the plain way.
public sealed partial class Runner
{
    private const double PathWait = 12; // the longest to wait for vnavmesh to find a path

    private Vector3? _landSpot;  // where this flight lands; null = the plain way
    private float _landStop;     // stop flying this far above / before it
    private bool _tookOff;
    private bool _flyPlain;      // no landing place or no path to it: fly to the spot itself
    private int _humanFails;     // walks that did not arrive in this step: the plain way from the second on

    private bool Human => _c.HumanMove && !InDuty();

    private static float Rand(float from, float to) => from + (to - from) * Random.Shared.NextSingle();

    private Task Pause(double from, double to) =>
        Human ? Wait(from + (to - from) * Random.Shared.NextDouble()) : Task.CompletedTask;

    private async Task<List<Vector3>?> FindPath(Vector3 from, Vector3 to, bool fly, double limit = PathWait)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        if (Game.Pathfind(from, to, fly, cancel.Token) is not { } task)
            return null;
        try
        {
            var until = Now + limit;
            while (!task.IsCompleted && Now < until)
                await Plugin.Framework.DelayTicks(1, _cts.Token);
        }
        finally
        {
            if (!task.IsCompleted)
                cancel.Cancel(); // vnavmesh works on one path at a time: do not keep the next one waiting
        }
        // vnavmesh adds the destination itself even when a walk does not get there, and gives an empty path when there is none
        return task.IsCompletedSuccessfully && task.Result is { Count: > 1 } p && (fly || Vector3.Distance(p[^2], p[^1]) < 1.5f) ? [.. p] : null;
    }

    // wait until close to the point; false when the way there ended or got nowhere, or something attacks
    private async Task<bool> UntilNear(Vector3 dest, float stop, double limit, bool flat = true)
    {
        float Dist() => flat ? Game.Distance2D(Game.PlayerPos, dest) : Vector3.Distance(Game.PlayerPos, dest);
        var (start, moved, last) = (Now, Now, Game.PlayerPos);
        while (true)
        {
            if (Dist() <= stop)
                return true;
            if (Now - start > limit || Game.Condition(Cond.BetweenAreas) || Game.Condition(Cond.Dead)
                || Game.Condition(Cond.InCombat) && !Game.Condition(Cond.Mounted))
                return false;
            if (!Game.NavRunning && Now - start > 0.5)
                return false;
            if (Vector3.Distance(last, Game.PlayerPos) > 0.5f)
                (last, moved) = (Game.PlayerPos, Now);
            else if (Now - moved > 3)
                return false;
            await Plugin.Framework.DelayTicks(1, _cts.Token);
        }
    }

    // walk to within stop of the point and stop there
    private async Task<bool> WalkNear(Vector3 dest, float stop, double limit)
    {
        if (Game.Distance2D(Game.PlayerPos, dest) <= stop)
            return true;
        var path = Human && _humanFails == 0 ? await FindPath(Game.PlayerPos, Game.NearestMeshPoint(dest) ?? dest, false) : null;
        if (path != null)
            Game.FollowPath(HumanPath.Bend(path, Game.NearestMeshPoint, Random.Shared), false);
        else if (!Game.NavMoveTo(dest, false))
            return false;
        var ok = await UntilNear(dest, stop, limit);
        Game.NavStop();
        if (!ok)
            _humanFails++;
        return ok;
    }

    // a place to land around the spot: 1 in 3 within digging reach, otherwise some steps away, more often on the side we come
    // from. It has to be on about the same height and a short walk from the spot. null = none found
    private async Task<Vector3?> PickLanding(Vector3 spot)
    {
        var from = Game.PlayerPos - spot;
        var side = MathF.Atan2(from.X, from.Z);
        for (var i = 0; i < 6; i++)
        {
            var onSpot = Random.Shared.Next(3) == 0;
            var dist = onSpot ? Rand(0.5f, Math.Max(0.6f, _c.DigRadius - 0.8f)) : Rand(4, Math.Clamp(_c.WalkRadius - 4, 5, 11));
            var a = side + Rand(-1.9f, 1.9f);
            var want = spot + new Vector3(MathF.Sin(a) * dist, 0, MathF.Cos(a) * dist);
            if (Game.NearestMeshPoint(want, 2, 5) is not { } p || Game.Distance2D(p, want) > 1.5f || Math.Abs(p.Y - spot.Y) > 4)
                continue;
            if (Game.Distance2D(p, spot) < _c.DigRadius - 0.5f && Math.Abs(p.Y - spot.Y) < 1.5f)
                return p;
            if (await FindPath(p, spot, false) is { } walk && HumanPath.Length(walk) < Vector3.Distance(p, spot) * 1.5f + 2)
                return p;
        }
        return null;
    }

    // Fly to a landing place near the spot, on longer flights by a point off to one side. A long path can take vnavmesh 10 s
    // and more, a short climb nothing: so take off first and find the rest on the way. false: fly the plain way from here
    private async Task<bool> HumanFly(Vector3 spot)
    {
        if (await PickLanding(spot) is not { } land)
            return false;
        var goal = land + new Vector3(0, 0.5f, 0);
        var at = Game.PlayerPos;
        if (HumanPath.SidePoint(at, goal, Random.Shared) is { } side)
        {
            var up = HumanPath.Climb(at, side, Random.Shared);
            if (await FindPath(at, up, true, 3) is { } climb)
            {
                Game.FollowPath(climb, true);
                at = up;
            }
            if (await FindPath(at, side, true, 4) is { } first)
            {
                FlyOn(first);
                at = side;
            }
        }
        if (await FindPath(at, goal, true, 25) is not { } last || !Game.Condition(Cond.Mounted))
            return false;
        FlyOn(last);
        (_landSpot, _landStop) = (land, Rand(1.5f, 4));
        return true;
    }

    private static void FlyOn(List<Vector3> path) => Game.FollowPath([.. Game.Waypoints(), .. path], true);

    // some players run a few steps before they get on the mount
    private async Task StepsBeforeMount(Vector3 spot)
    {
        if (_tookOff || !Human)
            return;
        _tookOff = true;
        await Pause(0.3, 1.4);
        if (Random.Shared.Next(5) >= 2)
            return;
        var dir = spot - Game.PlayerPos;
        var a = MathF.Atan2(dir.X, dir.Z) + Rand(-0.6f, 0.6f);
        var dist = Rand(5, 13);
        var want = Game.PlayerPos + new Vector3(MathF.Sin(a) * dist, 0, MathF.Cos(a) * dist);
        if (Game.NearestMeshPoint(want, 3, 5) is { } p)
            await WalkNear(p, 1, 5);
        _humanFails = 0; // no harm when that did not work
    }
}
