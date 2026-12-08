using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FateRunner.Data;

namespace FateRunner.Core;

public sealed unsafe partial class FateEngine
{
    // ---------------- Choosing ----------------

    private bool KindAllowed(FateKind k) => k switch
    {
        FateKind.Kill => cfg.DoKill,
        FateKind.Boss => cfg.DoBoss,
        FateKind.HandIn => cfg.DoHandIn,
        FateKind.Escort => cfg.DoEscort,
        FateKind.Defend => cfg.DoDefend,
        _ => true,
    };

    /// <summary>FATEs worth going to, best first: the one you're standing in, then bonus, further along, nearer.</summary>
    public List<FateInfo> Candidates(IBattleChara me)
    {
        foreach (var k in blacklist.Where(b => b.Value < DateTime.UtcNow).Select(b => b.Key).ToList()) blacklist.Remove(k);
        var level = Game.JobLevel;
        var all = Fates.All().Where(f => Eligible(f, level)).ToList();
        var fresh = all.Where(f => f.Progress < cfg.SkipAboveProgress).ToList();
        if (fresh.Count > 0) all = fresh;
        // Sorted last, by the shared ordering (Order: OrderByDescending in-ring, then bonus, running, distance).
        return Order(all, me);
    }

    /// <summary>One FATE in the zone for the UI list: why it's next / skipped, and how far away.</summary>
    public sealed record FateRow(FateInfo Fate, string Why, bool Skipped, bool IsCurrent, bool IsNext, float Distance, bool Synced);

    /// <summary>Short lower-case name of a FATE kind ("kill", "hand-in"…). Same as <see cref="Fates.KindName"/>.</summary>
    public static string KindName(FateKind k) => Fates.KindName(k);

    /// <summary>
    /// Every FATE in the zone for the "FATEs here" list: the current one, then the order FateRunner would do them in,
    /// then the ones it skips with the reason. Read-only (doesn't touch the blacklist).
    /// </summary>
    public List<FateRow> Overview()
    {
        var rows = new List<FateRow>();
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null) return rows;
        var level = Game.JobLevel;
        var all = Fates.All().Where(f => f.Running || f.Preparing).ToList();
        var anyFresh = all.Any(f => f.Progress < cfg.SkipAboveProgress && Eligible(f, level));
        var order = Order(all.Where(f => Eligible(f, level) && (!anyFresh || f.Progress < cfg.SkipAboveProgress)), me);
        var cur = Running ? currentId : (ushort)0;
        var nextId = order.Select(f => f.Id).FirstOrDefault(id => id != cur);

        foreach (var f in order.OrderByDescending(f => f.Id == cur))
        {
            var dist = Vector3.Distance(me.Position, f.Position);
            var isCur = f.Id == cur;
            var bits = new List<string>();
            if (isCur) bits.Add("current"); else if (f.Id == nextId) bits.Add("next");
            if (f.Bonus) bits.Add("bonus");
            bits.Add(Fates.KindName(f.Kind));
            if (f.NeedsNpcStart) bits.Add("waiting for NPC");
            else if (!isCur) bits.Add($"{dist:0}y");
            rows.Add(new FateRow(f, string.Join(" · ", bits), false, isCur, f.Id == nextId && !isCur, dist, Fates.SyncedTo(f.Id)));
        }
        foreach (var f in all.Where(f => order.All(o => o.Id != f.Id)))
            rows.Add(new FateRow(f, "skipped · " + SkipReason(f, level), true, false, false, Vector3.Distance(me.Position, f.Position), false));
        return rows;
    }

    private bool Eligible(FateInfo f, int level) =>
        (f.Running || (f.NeedsNpcStart && cfg.StartNpcFates)) && KindAllowed(f.Kind) && !blacklist.ContainsKey(f.Id) &&
        f.Level <= level + 3 && (f.Preparing || f.SecondsLeft >= cfg.MinSecondsLeft);

    /// <summary>Best first: the one you're standing in, then bonus (if preferred), running, then nearer and further along.</summary>
    private List<FateInfo> Order(IEnumerable<FateInfo> fates, IGameObject me)
    {
        var inRing = Fates.CurrentId;
        return fates.OrderByDescending(f => f.Id == inRing)
                    .ThenByDescending(f => cfg.PreferBonus && f.Bonus)
                    .ThenByDescending(f => f.Running)
                    .ThenBy(f => Vector3.Distance(me.Position, f.Position) - f.Progress * 3f)
                    .ToList();
    }

    private string SkipReason(FateInfo f, int level)
    {
        if (!KindAllowed(f.Kind)) return $"{Fates.KindName(f.Kind)} turned off";
        if (blacklist.ContainsKey(f.Id)) return "couldn't reach it";
        if (f.Level > level + 3) return $"Lv{f.Level}, too high";
        if (f.Preparing && !f.NeedsNpcStart) return "not started yet";
        if (f.Preparing && !cfg.StartNpcFates) return "needs an NPC to start";
        if (f.SecondsLeft < cfg.MinSecondsLeft) return "almost over";
        if (f.Progress >= cfg.SkipAboveProgress) return $"{f.Progress}% done";
        return "not worth it";
    }

    private void TickChoosing(IBattleChara me)
    {
        if ((uint)Plugin.ClientState.TerritoryType != TargetZone || !UsableZones().Contains(TargetZone)) { Enter(RunPhase.ToZone, "Back to a FATE zone"); return; }
        if (Plugin.Condition[ConditionFlag.InCombat] && FightAttackers(me)) return;
        StopFighting();
        var pick = Candidates(me).FirstOrDefault();
        if (pick == null)
        {
            if (emptySince == DateTime.MinValue) emptySince = DateTime.UtcNow;
            var waited = DateTime.UtcNow - emptySince;
            Status = $"No FATEs to do in {FateZones.Name(TargetZone)} — waiting ({(int)waited.TotalSeconds}s)";
            if (waited > TimeSpan.FromSeconds(cfg.EmptyZoneWaitSeconds)) { emptySince = DateTime.MinValue; HopZone($"No FATEs in {FateZones.Name(TargetZone)}"); }
            return;
        }
        emptySince = DateTime.MinValue;
        currentId = pick.Id;
        Current = pick;
        npcTries = 0;
        escortNpc = 0;
        handInStage = 0;
        syncStartedAt = DateTime.MinValue;
        syncWarned = false;
        Enter(RunPhase.Travel, $"Going to {pick.Name}");
    }
}
