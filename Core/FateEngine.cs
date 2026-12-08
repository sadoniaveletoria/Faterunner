using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FateRunner.Data;
using FateRunner.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using CsGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace FateRunner.Core;

public enum RunPhase { Idle, ToZone, Choosing, Travel, StartNpc, InFate, AfterFate, Dead, Done, Failed }

/// <summary>
/// The FATE loop: be in a gemstone zone, pick the best FATE, fly there, level sync, and finish it — killing its enemies
/// (Wrath Combo's Auto-Rotation does the fighting), handing in items, following an escort, or talking to the NPC that
/// starts it. When the zone runs dry it hops to the next one; it stops at the gemstone goal (or near the cap).
/// </summary>
public sealed unsafe partial class FateEngine : IDisposable
{
    private readonly Configuration cfg;
    private readonly VNavmeshIpc nav;
    private readonly WrathComboIpc wrath;
    private readonly LifestreamIpc lifestream;
    private readonly Mover mover;
    private readonly BossModAi bossMod = new();
    private readonly Chocobo chocobo;
    private DateTime syncStartedAt = DateTime.MinValue;
    private bool syncWarned;

    public RunPhase Phase { get; private set; } = RunPhase.Idle;
    public string Status { get; private set; } = "Idle";
    public bool Running => Phase is not (RunPhase.Idle or RunPhase.Done or RunPhase.Failed);
    public bool BossModLoaded => bossMod.IsAvailable;
    public string BossModName => bossMod.Name;
    public FateInfo? Current { get; private set; }
    public RunGoal Goal { get; private set; }
    public int Target { get; private set; }
    public string? Requester { get; private set; }
    public int FatesDone { get; private set; }
    public int GemsAtStart { get; private set; }
    public int LevelAtStart { get; private set; }
    public DateTime StartedAt { get; private set; }
    public uint TargetZone { get; private set; }

    private DateTime phaseSince, nextTick, emptySince = DateTime.MinValue, lastSync, lastInteract, lastAutoAttack, diedAt;
    private readonly Dictionary<ushort, DateTime> blacklist = new();      // FATEs to leave alone for a while
    private readonly HashSet<uint> badZones = new();                      // zones we couldn't get to this run
    private int teleportTries, npcTries, handInStage;
    private ushort currentId;
    private uint escortNpc;
    private bool fighting;

    public FateEngine(Configuration cfg, VNavmeshIpc nav, WrathComboIpc wrath, LifestreamIpc lifestream)
    {
        this.cfg = cfg; this.nav = nav; this.wrath = wrath; this.lifestream = lifestream;
        mover = new Mover(cfg, nav);
        chocobo = new Chocobo(cfg);
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        if (Running) Stop("Unloaded");
    }

    // ---------------- Start / stop ----------------

    /// <summary>Starts a run. Returns why it can't, or null.</summary>
    public string? Start(RunGoal goal, int target, string? requester)
    {
        if (Running) return "already running.";
        if (Plugin.ObjectTable.LocalPlayer == null) return "not logged in.";
        if (!nav.IsAvailable) return "vnavmesh isn't loaded — it's needed to move around.";
        if (cfg.UseWrath && !wrath.IsAvailable) return "Wrath Combo isn't loaded — it does the fighting (or untick \"Use Wrath Combo\").";
        if (goal == RunGoal.Leveling ? FateZones.ForLevel(Game.JobLevel).Count == 0 : false)
            return $"no zone with FATEs for Lv{Game.JobLevel} that you've attuned to an aetheryte in.";
        if (goal != RunGoal.Leveling && GemZones().Count == 0)
        {
            var level = Game.JobLevel;
            var ticked = FateZones.All.Where(z => cfg.Zones.Contains(z)).ToList();
            if (ticked.Count == 0) return "no zones ticked — tick some under Zones.";
            var why = ticked.Select(z => !FateZones.Attuned(z) ? $"{FateZones.Name(z)}: no aetheryte attuned"
                                       : $"{FateZones.Name(z)}: needs Lv{FateZones.MinLevel(z)}").Take(4);
            return $"no zone you can farm (your job reads as Lv{level}) — {string.Join("; ", why)}.";
        }
        var gems = Game.Gemstones;
        if (goal == RunGoal.Gemstones && gems >= target) return $"you already have {gems:N0} Bicolor Gemstones (goal {target:N0}).";
        if (goal == RunGoal.Leveling && Game.JobLevel >= target) return $"your job is already Lv{Game.JobLevel} (target Lv{target}).";
        if (goal != RunGoal.Leveling && cfg.StopNearCap && gems >= Game.GemstoneCap - cfg.CapMargin) return $"you're at {gems:N0}/1,500 Bicolor Gemstones — spend some first.";

        Goal = goal;
        Target = goal == RunGoal.Leveling ? Math.Clamp(target, 1, 100) : Math.Clamp(target, 1, Game.GemstoneCap);
        LevelAtStart = Game.JobLevel;
        Requester = requester;
        FatesDone = 0;
        GemsAtStart = gems;
        StartedAt = DateTime.UtcNow;
        blacklist.Clear();
        badZones.Clear();
        chocobo.Reset();
        Current = null;
        currentId = 0;
        if (cfg.UseWrath)
        {
            if (!wrath.Acquire(true)) return "Wrath Combo refused control (check /xllog; reloading Wrath usually fixes it).";
            wrath.ReadyCurrentJob(Plugin.ObjectTable.LocalPlayer!.ClassJob.RowId, true);
        }
        if (cfg.UseBossModAi) bossMod.On();
        Plugin.Chat.Print($"[FateRunner] Started{(requester != null ? $" for {requester}" : "")}: " + goal switch
        {
            RunGoal.Gemstones => $"farming FATEs until {Target:N0} Bicolor Gemstones (have {gems:N0}).",
            RunGoal.Leveling => $"leveling with FATEs from Lv{Game.JobLevel} to Lv{Target}.",
            _ => "farming FATEs until stopped.",
        });
        Enter(RunPhase.ToZone, "Heading to a FATE zone");
        return null;
    }

    public void Stop(string reason) => Finish(RunPhase.Idle, reason);

    private void Finish(RunPhase end, string text)
    {
        mover.Stop();
        if (cfg.UseWrath) { wrath.SetAutoRotation(false); wrath.Release(); }
        bossMod.Off();
        fighting = false;
        Phase = end;
        Status = text;
        Current = null;
        if (end != RunPhase.Idle || text != "Unloaded")
            Plugin.Chat.Print($"[FateRunner] {text} — {FatesDone} FATE{(FatesDone == 1 ? "" : "s")}, +{Game.Gemstones - GemsAtStart:N0} gemstones.");
    }

    private void Enter(RunPhase p, string text)
    {
        Plugin.Log.Debug($"FateRunner: {Phase} -> {p} ({text})");
        Phase = p;
        Status = text;
        phaseSince = DateTime.UtcNow;
        mover.Reset();
    }

    private TimeSpan InPhase => DateTime.UtcNow - phaseSince;

    // ---------------- Tick ----------------

    private void OnUpdate(IFramework _)
    {
        if (!Running || DateTime.UtcNow < nextTick) return;
        nextTick = DateTime.UtcNow.AddMilliseconds(150);
        try { Tick(); }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "FateRunner tick");
            Finish(RunPhase.Failed, $"Error: {ex.Message}");
        }
    }

    private void Tick()
    {
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null) return;
        var c = Plugin.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return;

        // Dead: accept a raise, or return home after a while and come back.
        if (me.IsDead || c[ConditionFlag.Unconscious])
        {
            if (Phase != RunPhase.Dead) { diedAt = DateTime.UtcNow; StopFighting(); Enter(RunPhase.Dead, "Knocked out"); }
            TickDead();
            return;
        }
        if (Phase == RunPhase.Dead) { Enter(RunPhase.ToZone, "Back on your feet"); return; }

        // Goal / cap: checked between FATEs (rewards land when a FATE ends).
        if (Phase is RunPhase.Choosing or RunPhase.AfterFate or RunPhase.ToZone && GoalReached() is { } done)
        {
            Finish(RunPhase.Done, done);
            return;
        }

        chocobo.Tick();

        switch (Phase)
        {
            case RunPhase.ToZone: TickToZone(); break;
            case RunPhase.Choosing: TickChoosing(me); break;
            case RunPhase.Travel: TickTravel(me); break;
            case RunPhase.StartNpc: TickStartNpc(me); break;
            case RunPhase.InFate: TickInFate(me); break;
            case RunPhase.AfterFate:
                Status = "FATE done — collecting the reward";
                if (InPhase < TimeSpan.FromSeconds(4)) break;
                // Leveling: levelled into a better zone? Move up.
                if (Goal == RunGoal.Leveling && FateZones.ForLevel(Game.JobLevel) is { Count: > 0 } best &&
                    best[0] != TargetZone && FateZones.MinLevel(best[0]) > FateZones.MinLevel(TargetZone))
                {
                    TargetZone = best[0];
                    Plugin.Chat.Print($"[FateRunner] Lv{Game.JobLevel} — moving up to {FateZones.Name(TargetZone)} (Lv{FateZones.MinLevel(TargetZone)}+ FATEs).");
                    Enter(RunPhase.ToZone, $"Travelling to {FateZones.Name(TargetZone)}");
                    break;
                }
                Enter(RunPhase.Choosing, "Looking for the next FATE");
                break;
        }
    }

    private string? GoalReached()
    {
        if (Goal == RunGoal.Leveling) return Game.JobLevel >= Target ? $"Reached Lv{Game.JobLevel}" : null;
        var gems = Game.Gemstones;
        if (Goal == RunGoal.Gemstones && gems >= Target) return $"Reached {gems:N0} Bicolor Gemstones";
        if (cfg.StopNearCap && gems >= Game.GemstoneCap - cfg.CapMargin) return $"Bicolor Gemstones at {gems:N0}/1,500 — stopping before the cap";
        return null;
    }

    // ---------------- Death ----------------

    private void TickDead()
    {
        var since = DateTime.UtcNow - diedAt;
        // A raise was offered: take it.
        if (Game.Visible("SelectYesno") && since > TimeSpan.FromSeconds(1)) { Game.Callback("SelectYesno", 0); return; }
        Status = $"Knocked out — {(since.TotalSeconds < cfg.ReturnAfterDeathSeconds ? $"waiting for a raise ({cfg.ReturnAfterDeathSeconds - (int)since.TotalSeconds}s)" : "returning to the home point")}";
        if (since.TotalSeconds < cfg.ReturnAfterDeathSeconds) return;
        if (DateTime.UtcNow - lastInteract < TimeSpan.FromSeconds(8)) return;
        lastInteract = DateTime.UtcNow;
        ActionManager.Instance()->UseAction(ActionType.GeneralAction, 8); // Return
    }

    // ---------------- Helpers ----------------

    private void Blacklist(ushort id, string why)
    {
        blacklist[id] = DateTime.UtcNow.AddMinutes(10);
        Plugin.Log.Debug($"Skipping FATE {id} for 10 min: {why}");
    }

    private void Interact(IGameObject o)
    {
        lastInteract = DateTime.UtcNow;
        Plugin.Targets.Target = o;
        TargetSystem.Instance()->InteractWithObject((CsGameObject*)o.Address, false);
    }
}
