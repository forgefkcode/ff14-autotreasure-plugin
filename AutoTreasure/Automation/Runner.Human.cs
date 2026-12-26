namespace AutoTreasure.Automation;

// Moving like a person outside the vaults (setting HumanMove). Without it the character flies to the exact spot, stops, walks
// to its centre and acts, the same every time. With it:
//   - the whole flight is planned while getting on the mount: climb, cruise, glide down, landing right at the spot or a few
//     steps short of it. It never waits in the air
//   - walks take corners round, sprint on longer ways, and end at a different distance each time, as soon as things are in reach
//   - pauses before pressing something have no fixed length
// Every path comes from vnavmesh and is only bent where the ground allows it (HumanPath). When any of this does not work
// out, the steps fall back to the plain way.
public sealed partial class Runner
{
    private const double PathWait = 12; // the longest to wait for vnavmesh to find a path

    private Vector3? _landSpot;  // where this flight lands; null = the plain way
    private float _landStop;     // stop flying this far above / before it
    private bool _flyPlain;      // no landing place or no path to it: fly to the spot itself
    private int _humanFails;     // walks that did not arrive in this step: the plain way from the second on

    private bool Human => _c.HumanMove && !InDuty();

    private static float Rand(float from, float to) => from + (to - from) * Random.Shared.NextSingle();

    private Task Pause(double from, double to) =>
        Human ? Wait(from + (to - from) * Random.Shared.NextDouble()) : Task.CompletedTask;

    private async Task<List<Vector3>?> FindPath(Vector3 from, Vector3 to, bool fly, double limit = PathWait, bool openAir = false)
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
        // vnavmesh adds the destination itself even when the path does not get there, and gives an empty path
        // when there is none. Within one empty cell of its volume the answer is just start and end: right high up, but near the
        // ground it can also mean that there is no way out
        return task.IsCompletedSuccessfully && task.Result is { Count: > 1 } p && (Vector3.Distance(p[^2], p[^1]) < 1.5f || openAir && p.Count == 2) && HumanPath.WithoutRepeats(p) is { Count: > 1 } path ? path : null;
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
            Game.FollowPath(HumanPath.Steer(path, Game.NearestMeshPoint, Random.Shared), false);
        else if (!Game.NavMoveTo(dest, false))
            return false;
        if (path != null && HumanPath.Length(path) > Rand(18, 30) && !Game.Condition(Cond.InCombat) && !Game.Condition(Cond.Mounted))
        {
            await Wait(Rand(0.3f, 1));
            Game.GeneralAction(Game.GA.Sprint);
        }
        var ok = await UntilNear(dest, stop, limit);
        Game.NavStop();
        if (!ok)
            _humanFails++;
        return ok;
    }

    // A place to land: mostly within digging reach, otherwise a few steps short of the spot on the side we come from. It has to
    // be on about the same height and a short walk from the spot. null = none found
    private async Task<Vector3?> PickLanding(Vector3 spot)
    {
        var from = Game.PlayerPos - spot;
        var side = MathF.Atan2(from.X, from.Z);
        for (var i = 0; i < 8; i++)
        {
            var onSpot = i % 2 == 0 ? Random.Shared.Next(4) > 0 : Random.Shared.Next(2) > 0;
            var dist = onSpot ? Rand(0.3f, Math.Max(0.6f, _c.DigRadius - 0.8f)) : Rand(3.5f, 6.5f);
            var a = side + (onSpot ? Rand(-MathF.PI, MathF.PI) : Rand(-1, 1));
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

    private const double PlanTime = 8; // for a flight above everything
    private const int PlanTries = 8;

    // the flight to a landing place near the spot, complete before taking off; null = the plain way
    private async Task<(Vector3 Land, List<Vector3> Path)?> PlanFlight(Vector3 spot)
    {
        if (await PickLanding(spot) is not { } land)
            return null;
        var (from, goal) = (Game.PlayerPos + new Vector3(0, 1, 0), land + new Vector3(0, 0.5f, 0));
        if (Game.Distance2D(from, goal) >= HumanPath.FlightMin)
        {
            var top = HumanPath.Top(from, goal, (x, z) => Game.PointOnFloor(x, z)?.Y);
            // something far above both ends (floating islands): better below it, if there is a quick way
            if (_rePaths == 0 && top > Math.Max(from.Y, goal.Y) + 60 && await FindPath(from, goal, true, 2) is { } below)
                return (land, below);
            var until = Now + PlanTime;
            for (var i = 0; i < PlanTries && Now < until; i++)
            {
                if (Game.Condition(Cond.InCombat) && !Game.Condition(Cond.Mounted))
                    return null;
                // after getting stuck: not the same way again
                var (up, down) = HumanPath.Cruise(from, goal, top, i + _rePaths * 3, Random.Shared);
                if (await FindPath(from, up, true, 1.5) is { } climb && await FindPath(down, goal, true, 1.5) is { } glide
                    && await FindPath(up, down, true, 1.5, true) is { } cruise)
                    return (land, await Smooth(await Smooth(climb, cruise), glide));
            }
            return null; // the plain way looks for one long path itself
        }
        return await FindPath(from, goal, true) is { } path ? (land, path) : null;
    }

    // two paths as one, with a turn instead of the corner when the way across it is free
    private async Task<List<Vector3>> Smooth(List<Vector3> before, List<Vector3> after)
    {
        if (HumanPath.Turn(before, after) is { } turn && await FindPath(turn.Start, turn.End, true, 0.5, true) is { } across
            && HumanPath.Length(across) < Vector3.Distance(turn.Start, turn.End) * 1.02f)
            return [.. before.SkipLast(1), .. turn.Curve, .. after.Skip(1)];
        return [.. before, .. after.Skip(1)];
    }
}
