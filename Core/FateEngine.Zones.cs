using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FateRunner.Data;

namespace FateRunner.Core;

public sealed unsafe partial class FateEngine
{
    // ---------------- Zones ----------------

    /// <summary>Where to farm: leveling picks zones by your level; the gemstone goals use the zones you ticked.</summary>
    private List<uint> UsableZones()
        => (Goal == RunGoal.Leveling ? FateZones.ForLevel(Game.JobLevel) : GemZones()).Where(z => !badZones.Contains(z)).ToList();

    private List<uint> GemZones()
    {
        var level = Game.JobLevel;
        return FateZones.All.Where(z => cfg.Zones.Contains(z) && FateZones.Attuned(z) && level >= FateZones.MinLevel(z)).ToList();
    }

    private void TickToZone()
    {
        var here = (uint)Plugin.ClientState.TerritoryType;
        var zones = UsableZones();
        if (zones.Count == 0) { Finish(RunPhase.Failed, "No zone left to farm"); return; }
        if (TargetZone == 0 || !zones.Contains(TargetZone)) TargetZone = zones.Contains(here) ? here : zones[0];
        if (here == TargetZone)
        {
            teleportTries = 0;
            emptySince = DateTime.MinValue;
            Enter(RunPhase.Choosing, $"In {FateZones.Name(here)} — looking for FATEs");
            return;
        }
        Status = $"Travelling to {FateZones.Name(TargetZone)}";
        if (Plugin.Condition[ConditionFlag.InCombat] && FightAttackers(Plugin.ObjectTable.LocalPlayer!)) return;
        if (Plugin.Condition[ConditionFlag.Casting] || (lifestream.IsAvailable && lifestream.IsBusy)) { phaseSince = DateTime.UtcNow; return; }
        if (InPhase < TimeSpan.FromSeconds(teleportTries == 0 ? 0 : 12)) return;
        if (teleportTries >= 3)
        {
            Plugin.Chat.PrintError($"[FateRunner] Couldn't get to {FateZones.Name(TargetZone)} — skipping it this run.");
            badZones.Add(TargetZone);
            TargetZone = 0;
            teleportTries = 0;
            return;
        }
        if (Mover.Mounted) { mover.GeneralAction(23, 1.5); return; }
        teleportTries++;
        phaseSince = DateTime.UtcNow;
        if (!Game.Teleport(FateZones.Aetheryte(TargetZone), lifestream, cfg.PreferLifestream))
            Plugin.Log.Debug($"Teleport to {FateZones.Name(TargetZone)} refused (try {teleportTries})");
    }

    private void HopZone(string why)
    {
        var zones = UsableZones();
        if (!cfg.HopZones || zones.Count < 2) { Status = why; return; }
        var i = zones.IndexOf((uint)Plugin.ClientState.TerritoryType);
        TargetZone = zones[(i + 1) % zones.Count];
        Plugin.Chat.Print($"[FateRunner] {why} — moving on to {FateZones.Name(TargetZone)}.");
        Enter(RunPhase.ToZone, $"Travelling to {FateZones.Name(TargetZone)}");
    }
}
