using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using FateRunner.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace FateRunner.Core;

/// <summary>
/// Getting from A to B: mount when it's far, take off where flying is unlocked, let vnavmesh fly/walk the route,
/// and come down on walkable ground near the destination before getting off.
/// </summary>
public sealed class Mover
{
    private readonly Configuration cfg;
    private readonly VNavmeshIpc nav;
    private readonly Dictionary<uint, DateTime> lastAction = new();
    private Vector3 lastDest = new(float.MaxValue), lastTarget = new(float.MaxValue);
    // No-progress guard: where we were when we last moved, and when.
    private Vector3 progressPos = new(float.MaxValue);
    private DateTime progressAt = DateTime.MinValue, lastStepAt = DateTime.MinValue;
    private Vector3 progressDest = new(float.MaxValue);
    private DateTime lastIssue = DateTime.MinValue, mountTryStart = DateTime.MinValue, mountRetryAfter = DateTime.MinValue;
    private int takeoffTries;
    // Landing: when it started, the spot being flown down to, which spot (0 = at the destination), and timers.
    private DateTime landStart = DateTime.MinValue, landStepAt = DateTime.MinValue, lowSince = DateTime.MinValue;
    private int landAttempt;
    private bool leavingSpot; // on the way from ground that couldn't be landed on to the next spot
    // A new route being worked out while the old one is still flown.
    private Task<List<Vector3>>? nextRoute;
    private Vector3 nextTarget;
    private float nextRange;
    private uint lastTerritory;
    private DateTime territoryChangedAt = DateTime.MinValue;

    public string Status { get; private set; } = "";

    public Mover(Configuration cfg, VNavmeshIpc nav) { this.cfg = cfg; this.nav = nav; }

    public static bool Mounted => Plugin.Condition[ConditionFlag.Mounted];
    public static bool Airborne => Plugin.Condition[ConditionFlag.InFlight] || Plugin.Condition[ConditionFlag.Diving];

    public void Reset()
    {
        lastDest = lastTarget = progressPos = new Vector3(float.MaxValue);
        progressAt = DateTime.MinValue;
        takeoffTries = 0;
        mountTryStart = DateTime.MinValue;
        landStart = landStepAt = lowSince = DateTime.MinValue;
        landAttempt = 0;
        leavingSpot = false;
        nextRoute = null;
        onTrail = false;
    }

    public void Stop() { nav.Stop(); Reset(); }

    /// <summary>
    /// One step towards <paramref name="dest"/>. True once within <paramref name="range"/> (on the ground, off the mount
    /// if <paramref name="dismount"/>). <paramref name="mountAbove"/>: only mount when further than this.
    /// </summary>
    public bool Step(Vector3 dest, float range, bool dismount = true, float mountAbove = 30f)
    {
        TrackTerritory();
        onTrail = false;
        if (BackingOff) { Status = "Backing off from a wall"; return false; }
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null || !CanActNow()) return false;
        if (!nav.IsReady) { Status = $"Waiting for vnavmesh ({nav.BuildProgress:P0})"; return false; }

        var dist = Vector3.Distance(me.Position, dest);
        var flat = Vector2.Distance(new Vector2(me.Position.X, me.Position.Z), new Vector2(dest.X, dest.Z));

        // Arrived in the air: come down onto walkable ground before getting off (the game won't dismount from high
        // up or over ground you can't land on). Sticky once started, so trying a spot a little further out doesn't
        // flip back to normal travel.
        // vnavmesh is aimed at a ground point near dest, and stops once that point is within range — so count that
        // as arrived too, or we'd keep asking it to go somewhere it says we already are.
        var nearTarget = Vector3.Distance(lastDest, dest) < 4f && Vector3.Distance(me.Position, lastTarget) <= range;

        // Not moving for a while although not there (vnavmesh keeps finishing at once): close enough counts.
        // Restart the clock when we moved, when it's a new destination, or when Step wasn't being called (fighting,
        // talking…), so standing still on purpose doesn't count.
        var now = DateTime.UtcNow;
        if (Vector3.Distance(me.Position, progressPos) > 1.5f || nav.IsPathfinding || Vector3.Distance(progressDest, dest) > 4f ||
            now - lastStepAt > TimeSpan.FromSeconds(1))
        {
            progressPos = me.Position;
            progressAt = now;
            progressDest = dest;
        }
        lastStepAt = now;
        var noProgress = progressAt != DateTime.MinValue && DateTime.UtcNow - progressAt > TimeSpan.FromSeconds(6)
                         && !Plugin.Condition[ConditionFlag.InCombat] && flat <= Math.Max(range, 8f) * 2f;

        var landing = landStart != DateTime.MinValue && flat <= Math.Max(range, 8f) + 18f;
        if (Airborne && (dist <= range || flat <= Math.Max(range, 8f) || landing || nearTarget || noProgress))
        {
            Land(me.Position, dest, range);
            return false;
        }
        if (!Airborne) { landStart = landStepAt = lowSince = DateTime.MinValue; landAttempt = 0; leavingSpot = false; }

        // Arrived.
        if (dist <= range || nearTarget || noProgress)
        {
            if (dismount && Mounted)
            {
                if (nav.IsBusy) nav.Stop();
                GeneralAction(23, 1.5); // Dismount
                Status = "Dismounting";
                return false;
            }
            if (nav.IsBusy) nav.Stop();
            Status = "";
            return true;
        }

        // Mount up for longer trips.
        if (!Mounted && cfg.UseMount && dist > mountAbove && !Plugin.Condition[ConditionFlag.InCombat] && DateTime.UtcNow >= mountRetryAfter)
        {
            if (mountTryStart == DateTime.MinValue) mountTryStart = DateTime.UtcNow;
            if (DateTime.UtcNow - mountTryStart > TimeSpan.FromSeconds(8))
            {
                mountTryStart = DateTime.MinValue;
                mountRetryAfter = DateTime.UtcNow.AddSeconds(30);
            }
            else
            {
                if (nav.IsBusy) nav.Stop();
                GeneralAction(9, 3.0); // Mount Roulette
                Status = "Mounting up";
                return false;
            }
        }
        if (Mounted) mountTryStart = DateTime.MinValue;

        // Take off where flying is unlocked. The tries are per take-off: one that worked, or a new mount, starts over.
        if (Airborne || !Mounted) takeoffTries = 0;
        var fly = cfg.Fly && Mounted && CanFlyHere();
        if (fly && !Airborne && dist > 40f && takeoffTries < 4)
        {
            if (nav.IsBusy) nav.Stop();
            if (GeneralAction(2, 1.5)) takeoffTries++; // Jump = take off while mounted
            Status = "Taking off";
            return false;
        }

        // Path there (re-path when the target moved or the route ended early).
        var moved = Vector3.Distance(lastDest, dest) > 4f;
        var stale = !nav.IsBusy && DateTime.UtcNow - lastIssue > TimeSpan.FromSeconds(2);
        if (!nav.IsPathfinding && (moved || stale))
        {
            lastDest = dest;
            lastIssue = DateTime.UtcNow;
            var target = dest;
            // Flying in: aim for walkable ground just short of the spot so the landing is clean.
            if (Airborne && nav.GroundPoint(dest.X, dest.Z, dest.Y) is { } ground) target = ground;
            lastTarget = target;
            var stop = Math.Max(1f, range - 0.5f);
            // Already flying somewhere: change course without turning back (see SwapRoute).
            if (Airborne && nav.IsMoving && nav.Pathfind(me.Position, target, true) is { } route)
            {
                nextRoute = route;
                nextTarget = target;
                nextRange = stop;
            }
            else
            {
                nextRoute = null;
                nav.PrepareMove();
                nav.MoveCloseTo(target, stop, Airborne);
            }
        }
        Status = nav.IsPathfinding ? "Finding a path" : $"{(Airborne ? "Flying" : Mounted ? "Riding" : "Running")} ({dist:0}y)";
        return false;
    }

    // Stuck in the air: following a route without getting anywhere.
    private Vector3 airPos = new(float.MaxValue);
    private DateTime airMovedAt = DateTime.MinValue, backOffUntil = DateTime.MinValue, trailAgainAt = DateTime.MinValue;
    private DateTime landingAt = DateTime.MinValue, stuckAt = DateTime.MinValue; // last tick spent landing; last time stuck
    private DateTime wallLoggedAt = DateTime.MinValue;
    private Vector3 stuckPos;
    private int stuckTries; // times in a row around the same place
    private bool BackingOff => DateTime.UtcNow < backOffUntil;

    /// <summary>
    /// Every tick: takes over new routes, and when a route in the air gets nowhere for 2 seconds (pushing against a wall)
    /// backs off and up, after which a fresh route is worked out from there.
    /// </summary>
    public void Update()
    {
        SwapRoute();
        if (Plugin.ObjectTable.LocalPlayer is not { } me) return;
        var now = DateTime.UtcNow;
        // Landing has its own way of giving up on a spot, which starting over here would undo.
        var landing = now - landingAt < TimeSpan.FromSeconds(1);
        if (!Airborne || !nav.IsMoving || BackingOff || landing || !CanActNow() || Vector3.Distance(me.Position, airPos) > 2f)
        {
            airPos = me.Position;
            airMovedAt = now;
            return;
        }
        if (now - airMovedAt < TimeSpan.FromSeconds(2)) return;
        var ahead = nav.Waypoints is { Count: > 0 } w ? w[0] - me.Position : Vector3.Zero;
        ahead.Y = 0;
        var back = ahead.Length() > 0.5f ? Vector3.Normalize(ahead) * -8f : Vector3.Zero;
        // Stuck around here again: higher each time, to get over what a new route keeps running into.
        stuckTries = now - stuckAt < TimeSpan.FromSeconds(30) && Vector3.Distance(me.Position, stuckPos) < 40f ? Math.Min(stuckTries + 1, 4) : 1;
        stuckAt = now;
        stuckPos = me.Position;
        Plugin.Log.Debug($"Stuck in the air at {me.Position:0}{(onTrail ? " on the leader's trail" : "")} — backing off ({stuckTries})");
        if (onTrail) trailAgainAt = now.AddSeconds(10);
        Reset(); // forgets the destination, so the next step works out a new route
        nav.PrepareMove();
        nav.MoveAlong(new List<Vector3> { me.Position + back + new Vector3(0, 8 * stuckTries, 0) }, true);
        backOffUntil = now.AddSeconds(1 + 0.5 * stuckTries);
        airMovedAt = now;
    }

    /// <summary>Something solid on the straight line between two points in the air.</summary>
    private static bool WallBetween(Vector3 from, Vector3 to)
    {
        var way = to - from;
        var far = way.Length();
        if (far < 1f) return false;
        foreach (var up in new[] { 0.5f, 2.5f })
            if (FFXIVClientStructs.FFXIV.Common.Component.BGCollision.BGCollisionModule.RaycastMaterialFilter(
                    from + new Vector3(0, up, 0), way / far, out _, far)) return true;
        return false;
    }

    private bool onTrail; // the route being flown is the leader's trail

    /// <summary>
    /// Flies after someone along their own trail. False if that isn't possible (not in the air, or too far from it).
    /// </summary>
    public bool FlyTrail(Trail trail, Vector3 leader)
    {
        if (!Airborne || !CanActNow() || !nav.IsReady || Plugin.ObjectTable.LocalPlayer is not { } me) return false;
        if (BackingOff) return true;
        if (DateTime.UtcNow < trailAgainAt) return false; // it got us stuck: use worked-out routes for a while
        if (onTrail && nav.IsMoving)
        {
            if (trail.Extend(nav.Waypoints, leader) is { } longer) nav.MoveAlong(longer, true);
            return true;
        }
        // Caught up: let them get a little ahead before setting off again, rather than stopping and starting.
        if (Vector3.Distance(me.Position, leader) < Trail.Gap * 2.5f) return true;
        if (trail.Join(me.Position, leader) is not { } route) return false;
        if (route.Count == 0) return true;
        if (WallBetween(me.Position, route[0])) // vnavmesh finds the way round to them
        {
            if (DateTime.UtcNow - wallLoggedAt > TimeSpan.FromSeconds(5))
            {
                wallLoggedAt = DateTime.UtcNow;
                Plugin.Log.Debug($"Wall between {me.Position:0} and the leader's trail at {route[0]:0} — going round");
            }
            return false;
        }
        Reset();
        nav.PrepareMove();
        nav.MoveAlong(route, true);
        onTrail = true;
        Plugin.Log.Debug($"Flying the leader's trail ({route.Count} points)");
        return true;
    }

    /// <summary>Gets on the mount, however near the destination. True while that's still to happen.</summary>
    public bool MountUp()
    {
        if (Mounted) { mountTryStart = DateTime.MinValue; return false; }
        if (!cfg.UseMount || Plugin.Condition[ConditionFlag.InCombat] || DateTime.UtcNow < mountRetryAfter) return false;
        if (mountTryStart == DateTime.MinValue) mountTryStart = DateTime.UtcNow;
        if (DateTime.UtcNow - mountTryStart > TimeSpan.FromSeconds(8)) // can't mount here
        {
            mountTryStart = DateTime.MinValue;
            mountRetryAfter = DateTime.UtcNow.AddSeconds(30);
            return false;
        }
        if (nav.IsBusy) nav.Stop();
        GeneralAction(9, 3.0); // Mount Roulette
        return true;
    }

    /// <summary>Takes off, however near the destination. True while that's still to happen.</summary>
    public bool TakeOff()
    {
        if (Airborne || !Mounted) { takeoffTries = 0; return false; }
        if (!cfg.Fly || takeoffTries >= 4 || !CanFlyHere()) return false;
        if (nav.IsBusy) nav.Stop();
        if (GeneralAction(2, 1.5)) takeoffTries++;
        return true;
    }

    /// <summary>
    /// Takes over a new route once it's worked out. vnavmesh's own way of doing this starts the route where you were when
    /// it was asked for; you've flown on since, so it turns you (and the camera) back to that point every time.
    /// </summary>
    private void SwapRoute()
    {
        if (nextRoute is not { IsCompleted: true } done) return;
        nextRoute = null;
        if (!done.IsCompletedSuccessfully || !Airborne || !nav.IsReady || Plugin.ObjectTable.LocalPlayer is not { } me) return;
        var route = Ahead(done.Result, me.Position, nextTarget, nextRange);
        if (route.Count == 0) return;
        nav.PrepareMove();
        nav.MoveAlong(route, true);
    }

    /// <summary>The part of a route still ahead of <paramref name="me"/>, ending <paramref name="range"/> short of the target.</summary>
    public static List<Vector3> Ahead(IReadOnlyList<Vector3> route, Vector3 me, Vector3 target, float range)
    {
        var r = new List<Vector3>(route);
        if (r.Count > 1) r.RemoveAt(0); // where we were when it was asked for
        while (r.Count > 1 && Vector3.Distance(r[0], me) is var d && (d < 6f || d < 15f && Vector3.Dot(r[0] - me, r[1] - me) < 0)) r.RemoveAt(0);
        // End at the first point within range, or else partway along the last leg.
        while (r.Count > 1 && Vector3.Distance(r[^2], target) <= range) r.RemoveAt(r.Count - 1);
        if (r.Count == 0) return r;
        var leg = r[^1] - (r.Count > 1 ? r[^2] : me);
        if (Vector3.Distance(r[^1], target) > 1f) return r;
        if (leg.Length() <= range) r.RemoveAt(r.Count - 1);
        else r[^1] -= Vector3.Normalize(leg) * range;
        return r;
    }

    /// <summary>
    /// Getting down from the air near <paramref name="dest"/>: fly down to walkable ground (right at the destination
    /// first, then spots around it), and once only a few yalms up, dismount — which lands and gets off. A spot that
    /// can't be landed on, or that vnavmesh can't reach, is given up after a few seconds for the next one.
    /// </summary>
    private void Land(Vector3 pos, Vector3 dest, float range)
    {
        nextRoute = null; // landing has its own routes
        var now = DateTime.UtcNow;
        landingAt = now;
        if (landStart == DateTime.MinValue) { landStart = now; landAttempt = 0; landStepAt = lowSince = DateTime.MinValue; leavingSpot = false; }

        var under = nav.GroundPoint(pos.X, pos.Z, pos.Y);
        var height = under is { } g ? pos.Y - g.Y : 99f;

        var ended = landStepAt != DateTime.MinValue && !nav.IsBusy && now - landStepAt > TimeSpan.FromSeconds(1.5);
        var tooLong = landStepAt != DateTime.MinValue && now - landStepAt > TimeSpan.FromSeconds(10);
        // Leaving a bad spot starts out just as low (against a cliff, say): let that route run before trying to land again.
        if (ended || tooLong) leavingSpot = false;

        if (height < 4.5f && !leavingSpot)
        {
            // Low enough: dismount lands and gets off.
            if (nav.IsBusy) nav.Stop();
            if (lowSince == DateTime.MinValue) lowSince = now;
            GeneralAction(23, 1.5);
            Status = "Landing";
            // Still in the air a while later: this ground can't be landed on (water, a roof, a slope) — try another.
            if (now - lowSince > TimeSpan.FromSeconds(4)) { lowSince = DateTime.MinValue; leavingSpot = true; FlyDownTo(pos, dest, range); }
            return;
        }
        lowSince = DateTime.MinValue;

        // High up: fly down to a landing spot; pick the next spot when the route ended high or took too long.
        if (landStepAt == DateTime.MinValue || ended || tooLong)
        {
            if (nav.IsBusy) nav.Stop();
            FlyDownTo(pos, dest, range);
        }
        Status = landAttempt <= 1 ? $"Coming down to land ({height:0}y up)" : $"Looking for a spot to land (try {landAttempt})";
    }

    private void FlyDownTo(Vector3 pos, Vector3 dest, float range)
    {
        landStepAt = DateTime.UtcNow;
        // Spot 0: the destination itself. Then a spiral around it, staying close enough to count as arrived.
        for (var tries = 0; tries < 12; tries++)
        {
            var n = landAttempt++ % 13;
            Vector3 probe;
            if (n == 0) probe = dest;
            else
            {
                var angle = n * 2.4f; // ~137°, spreads the spots evenly
                var r = Math.Min(4f + 2.5f * n, Math.Max(range, 8f) + 15f);
                probe = dest + new Vector3(MathF.Cos(angle) * r, 0, MathF.Sin(angle) * r);
            }
            if (nav.GroundPoint(probe.X, probe.Z, Math.Max(pos.Y, dest.Y)) is not { } spot) continue;
            nav.PrepareMove();
            nav.MoveCloseTo(spot, 0.5f, true);
            return;
        }
    }

    public static unsafe bool CanFlyHere()
    {
        if (!Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(Plugin.ClientState.TerritoryType, out var terr)) return false;
        var currents = terr.AetherCurrentCompFlgSet.RowId;
        if (currents == 0) return false;
        var ps = PlayerState.Instance();
        return ps != null && ps->IsAetherCurrentZoneComplete(currents);
    }

    /// <summary>Uses a general action (mount, jump, dismount…) when the game accepts it, at most once per cooldown.</summary>
    public unsafe bool GeneralAction(uint actionId, double cooldownSeconds)
    {
        if (lastAction.TryGetValue(actionId, out var last) && (DateTime.UtcNow - last).TotalSeconds < cooldownSeconds) return false;
        if (!CanActNow()) return false;
        var am = ActionManager.Instance();
        if (am == null || am->AnimationLock > 0) return false;
        if (am->GetActionStatus(ActionType.GeneralAction, actionId) != 0) return false;
        lastAction[actionId] = DateTime.UtcNow;
        return am->UseAction(ActionType.GeneralAction, actionId);
    }

    /// <summary>Not zoning, casting, in a cutscene/event, dead, or still settling after a zone change.</summary>
    public bool CanActNow()
    {
        var c = Plugin.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.Casting] ||
            c[ConditionFlag.Jumping] || c[ConditionFlag.Occupied] || c[ConditionFlag.OccupiedInEvent] ||
            c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.Unconscious])
            return false;
        return DateTime.UtcNow - territoryChangedAt > TimeSpan.FromSeconds(2.5);
    }

    private void TrackTerritory()
    {
        var t = (uint)Plugin.ClientState.TerritoryType;
        if (t == lastTerritory) return;
        lastTerritory = t;
        territoryChangedAt = DateTime.UtcNow;
    }
}
