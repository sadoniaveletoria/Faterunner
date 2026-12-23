using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FateRunner.Data;

namespace FateRunner.Core;

/// <summary>
/// Hunting the Knowledge Crystal's enemies between FATEs: fight one that's in sight, else fly round the places they're
/// usually found. A FATE worth doing comes first, except before an enemy that's already close by.
/// </summary>
public sealed unsafe partial class FateEngine
{
    /// <summary>Close enough to a spot that enemies there would be loaded.</summary>
    private const float SpotSeen = 45f;
    /// <summary>A wanted enemy this close is slain before going to a FATE.</summary>
    private const float CloseBy = 60f;
    private readonly HashSet<Vector3> huntSeen = new();              // spots looked at on this round
    private readonly Dictionary<ulong, DateTime> huntSkip = new();   // enemies we couldn't kill, for a while
    private readonly Dictionary<uint, int> huntRounds = new();       // per enemy: full rounds without finding it
    private ulong huntMob;
    private DateTime huntMobSince, huntSpotSince, huntFateCheck;
    private Vector3? huntSpot;

    private void ResetHunt()
    {
        huntSeen.Clear();
        huntSkip.Clear();
        huntRounds.Clear();
        huntMob = 0;
        huntSpot = null;
        Relic.GaveUp.Clear();
    }

    private List<CrystalEnemy> HuntList()
        => Goal == RunGoal.Relic && RelicStep == RelicStep.FinalPhantasm ? Relic.EnemiesLeft((uint)Plugin.ClientState.TerritoryType) : new();

    /// <summary>This zone still needs FATEs (always, except in a relic zone that's only missing enemies).</summary>
    private bool WantsFates => Goal != RunGoal.Relic || Relic.InZone(RelicStep, TargetZone) is not { } p || p.Have < p.Need;

    private IBattleNpc? NearestWanted(IBattleChara me, List<CrystalEnemy> wanted, float within = float.MaxValue)
        => wanted.Count == 0 ? null
         : Plugin.ObjectTable.OfType<IBattleNpc>().Where(o => Huntable(o, wanted) && Vector3.Distance(o.Position, me.Position) <= within)
                 .OrderBy(o => Vector3.Distance(o.Position, me.Position)).FirstOrDefault();

    /// <summary>A wanted enemy worth stopping for: close by, or when following, right by the leader while they aren't busy.</summary>
    private IBattleNpc? WantedHere(IBattleChara me, List<CrystalEnemy> wanted)
        => !Following ? NearestWanted(me, wanted, CloseBy)
         : LeaderIsFree && NearestWanted(me, wanted, CloseBy) is { } mob && Vector3.Distance(mob.Position, leader!.Position) <= ByLeader ? mob : null;

    /// <summary>Starts hunting if there's something to hunt here, or only if it's <paramref name="closeBy"/>.</summary>
    private bool TryHunt(IBattleChara me, bool closeBy = false)
    {
        var wanted = HuntList();
        if (wanted.Count == 0 || closeBy && WantedHere(me, wanted) == null) return false;
        Current = null;
        currentId = 0;
        huntMob = 0;
        huntSpot = null;
        Enter(RunPhase.Hunt, "Looking for the crystal's enemies");
        return true;
    }

    private void TickHunt(IBattleChara me)
    {
        var now = DateTime.UtcNow;
        var inCombat = Plugin.Condition[ConditionFlag.InCombat];
        var wanted = HuntList();
        if (wanted.Count == 0 || (uint)Plugin.ClientState.TerritoryType != TargetZone)
        {
            StopFighting();
            mover.Stop();
            Enter(RunPhase.Choosing, "Looking for the next FATE");
            return;
        }

        // Following: leave it when the leader fights, joins a FATE or sets off, unless we're already fighting it.
        if (Following && !inCombat && !LeaderIsFree)
        {
            StopFighting();
            mover.Stop();
            Enter(RunPhase.Choosing, "Back to the party leader");
            return;
        }

        // The enemy being fought, else the nearest wanted one in sight.
        var mob = huntMob != 0 ? ByObjectId(huntMob) as IBattleNpc : null;
        if (mob != null && (!Huntable(mob, wanted) || now - huntMobSince > TimeSpan.FromSeconds(90)))
        {
            if (!mob.IsDead && mob.CurrentHp > 0) huntSkip[huntMob] = now.AddMinutes(5); // out of reach, or won't be pulled
            mob = null;
        }
        if (mob == null)
        {
            huntMob = 0;
            if (inCombat && !Mover.Airborne && FightAttackers(me)) return;
            mob = WantedHere(me, wanted);
            if (mob == null && Following)
            {
                StopFighting();
                mover.Stop();
                Enter(RunPhase.Choosing, "Back to the party leader");
                return;
            }
            if (mob == null && huntSpot == null && WaitForParty(me, leaving: false)) { StopFighting(); return; }
            if (mob == null && !inCombat && WantsFates && now >= huntFateCheck)
            {
                huntFateCheck = now.AddSeconds(2);
                if (Candidates(me).Count > 0)
                {
                    StopFighting();
                    mover.Stop();
                    Enter(RunPhase.Choosing, "A FATE is up");
                    return;
                }
            }
            mob ??= NearestWanted(me, wanted);
            if (mob != null)
            {
                huntMob = mob.GameObjectId;
                huntMobSince = now;
                huntSpot = null;
                huntRounds.Remove(mob.NameId);
            }
        }

        if (mob != null)
        {
            var name = mob.Name.TextValue;
            if (Mover.Mounted || Mover.Airborne || Vector3.Distance(me.Position, mob.Position) > 25f)
            {
                StopFighting();
                mover.Step(mob.Position, 15f);
                Status = $"Hunting {name}: {mover.Status}";
                return;
            }
            Engage(me, mob);
            Status = $"Hunting {name}";
            return;
        }

        StopFighting();
        if (huntSpot is { } at && Vector2.Distance(new(me.Position.X, me.Position.Z), new(at.X, at.Z)) <= SpotSeen) { huntSeen.Add(at); huntSpot = null; }
        else if (huntSpot is { } far && now - huntSpotSince > TimeSpan.FromMinutes(3)) { huntSeen.Add(far); huntSpot = null; } // can't get there
        if (huntSpot == null)
        {
            // An enemy whose every spot was empty starts another round; after three it's left for this run.
            foreach (var e in wanted.Where(e => e.Spots.All(huntSeen.Contains)))
            {
                foreach (var s in e.Spots) huntSeen.Remove(s);
                huntRounds[e.NameId] = huntRounds.GetValueOrDefault(e.NameId) + 1;
                if (huntRounds[e.NameId] < 3) continue;
                Relic.GaveUp.Add(e.NameId);
                Plugin.Chat.PrintError($"[FateRunner] Couldn't find a {CrystalEnemies.Name(e.NameId)} — leaving it out of this run.");
            }
            wanted = HuntList();
            if (wanted.Count == 0) return;
            huntSpot = wanted.SelectMany(e => e.Spots).Where(s => !huntSeen.Contains(s)).OrderBy(s => Vector3.Distance(s, me.Position)).First();
            huntSpotSince = now;
        }
        mover.Step(huntSpot.Value, 10f);
        Status = $"Looking for {string.Join(", ", wanted.Select(e => CrystalEnemies.Name(e.NameId)))}: {mover.Status}";
    }

    private bool Huntable(IBattleNpc o, List<CrystalEnemy> wanted)
        => o.ObjectKind == ObjectKind.BattleNpc && o.IsTargetable && !o.IsDead && o.CurrentHp > 0 && FateIdOf(o) == 0 &&
           wanted.Any(e => e.NameId == o.NameId) && !(huntSkip.TryGetValue(o.GameObjectId, out var until) && until > DateTime.UtcNow);
}
