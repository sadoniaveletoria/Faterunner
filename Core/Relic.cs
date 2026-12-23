using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Hooking;
using FateRunner.Data;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.Game.Network;

namespace FateRunner.Core;

/// <summary>The relic (Phantom weapon) steps that are done with FATEs in the Dawntrail zones.</summary>
public enum RelicStep
{
    /// <summary>Quest "Final Phantasm": 5 FATEs at the highest rating in each zone.</summary>
    FinalPhantasm = 0,
    /// <summary>First stage: 3 of each zone's demiatma (a random drop).</summary>
    Demiatma = 1,
    /// <summary>Obscurum stage: Crystal Paste, from any of the zones.</summary>
    CrystalPaste = 2,
}

/// <summary>
/// What a relic step still needs, per zone. Items are counted from your bags. Final Phantasm's progress lives on the
/// server, so FateRunner counts it itself: the game's FATE reward message says which rating you got, and gold ones are
/// saved per character. Opening the Knowledge Crystal corrects the counts to what the game says.
/// </summary>
public sealed unsafe class Relic : IDisposable
{
    public const int GoldPerZone = 5;
    public const int DemiatmaPerZone = 3;
    private const uint CrystalPasteItem = 50059;
    private const ushort FinalPhantasmQuest = 5505; // Quest row 71041

    /// <summary>The Dawntrail zones and each one's demiatma.</summary>
    private static readonly (uint Territory, uint Demiatma)[] ZoneItems =
    {
        (1187, 47744), // Urqopacha       Azurite
        (1188, 47745), // Kozama'uka      Verdigris
        (1189, 47746), // Yak T'el        Malachite
        (1190, 47747), // Shaaloani       Realgar
        (1191, 47748), // Heritage Found  Caput Mortuum
        (1192, 47749), // Living Memory   Orpiment
    };

    public static readonly uint[] Zones = ZoneItems.Select(z => z.Territory).ToArray();

    private readonly Configuration cfg;
    private readonly Hook<FateManager.Delegates.HandleFateRewardPacket>? rewardHook;

    /// <summary>Ratings can be read (if not, gold FATEs have to be counted by hand).</summary>
    public bool RatingsWork => rewardHook is { IsEnabled: true };

    public Relic(Configuration cfg)
    {
        this.cfg = cfg;
        try
        {
            rewardHook = Plugin.Interop.HookFromAddress<FateManager.Delegates.HandleFateRewardPacket>(
                (nint)FateManager.MemberFunctionPointers.HandleFateRewardPacket, OnFateReward);
            rewardHook.Enable();
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Couldn't watch FATE ratings"); }
        Plugin.Framework.Update += ReadCrystal;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= ReadCrystal;
        rewardHook?.Dispose();
    }

    private DateTime nextRead = DateTime.MinValue;

    /// <summary>When each zone's count was last read from the Knowledge Crystal's window (this session).</summary>
    public Dictionary<uint, DateTime> ReadAt { get; } = new();
    private readonly Dictionary<(uint Zone, uint Enemy), int> shown = new(); // what the open window last said (enemy 0 = gold FATEs)

    /// <summary>
    /// Takes the Knowledge Crystal's progress when its window opens or changes: the game's own numbers win. A number that
    /// just stays on screen isn't taken again, so it can't undo a gold FATE or a kill counted since.
    /// </summary>
    private void ReadCrystal(Dalamud.Plugin.Services.IFramework _)
    {
        try { WatchKill(); }
        catch (Exception ex) { Plugin.Log.Error(ex, "Watching the crystal's enemies"); watched = 0; }
        if (DateTime.UtcNow < nextRead) return;
        nextRead = DateTime.UtcNow.AddSeconds(0.5);
        try
        {
            if (CrystalReader.Read() is not { } page) { shown.Clear(); return; }
            foreach (var (zone, progress) in page)
            {
                if (Changed(zone, 0, progress.Gold) && Gold(zone) != progress.Gold) SetGold(zone, progress.Gold);
                foreach (var enemy in CrystalEnemies.All.Where(e => e.Territory == zone))
                {
                    var slain = progress.Slain.Contains(enemy.NameId);
                    if (Changed(zone, enemy.NameId, slain ? 1 : 0)) SetSlain(enemy.NameId, slain);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Reading the Knowledge Crystal");
            nextRead = DateTime.UtcNow.AddMinutes(1);
        }
    }

    private bool Changed(uint zone, uint enemy, int value)
    {
        if (shown.TryGetValue((zone, enemy), out var before) && before == value) return false;
        shown[(zone, enemy)] = value;
        ReadAt[zone] = DateTime.UtcNow;
        return true;
    }

    /// <summary>Uses the Knowledge Crystal, which opens its window. False if the game won't allow it now.</summary>
    public static bool OpenCrystal()
    {
        const uint knowledgeCrystal = 2003836;
        var am = ActionManager.Instance();
        return am != null && Game.ItemCount(knowledgeCrystal) > 0 &&
               am->GetActionStatus(ActionType.EventItem, knowledgeCrystal) == 0 && am->UseAction(ActionType.EventItem, knowledgeCrystal);
    }

    private void OnFateReward(FateManager* self, FateRewardPacket* packet)
    {
        try
        {
            if (packet != null) CountRating(packet->FateId, packet->Flags, packet->Medal);
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Reading a FATE's rating"); }
        rewardHook!.Original(self, packet);
    }

    private void CountRating(ushort fateId, FateRewardFlag flags, FateRewardMedal medal)
    {
        var zone = (uint)Plugin.ClientState.TerritoryType;
        Plugin.Log.Debug($"FATE {fateId} reward in {zone}: {medal}, flags {flags}");
        // Counted whether or not FateRunner is running, so FATEs you do yourself count too.
        if (medal != FateRewardMedal.Gold || !flags.HasFlag(FateRewardFlag.Success) || !Zones.Contains(zone)) return;
        if (!QuestAccepted || !OnQuestJob) return;
        SetGold(zone, Gold(zone) + 1);
    }

    // ---------------- Final Phantasm ----------------

    public static bool QuestAccepted
    {
        get
        {
            var qm = QuestManager.Instance();
            return qm != null && qm->IsQuestAccepted(FinalPhantasmQuest);
        }
    }

    /// <summary>The job Final Phantasm was accepted on (0 = unknown). Only that job makes progress.</summary>
    public static uint QuestJob
    {
        get
        {
            var qm = QuestManager.Instance();
            var quest = qm == null ? null : qm->GetQuestById(FinalPhantasmQuest);
            return quest == null ? 0u : quest->AcceptClassJob;
        }
    }

    public static bool OnQuestJob => QuestJob is 0 || Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId == QuestJob;

    public static string JobName(uint job)
        => Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out var j) ? j.Abbreviation.ExtractText() : $"job {job}";

    private int Gold(uint zone)
        => cfg.RelicGold.TryGetValue(Plugin.Player.ContentId, out var mine) ? mine.GetValueOrDefault(zone) : 0;

    public void SetGold(uint zone, int count)
    {
        var id = Plugin.Player.ContentId;
        if (id == 0) return;
        if (!cfg.RelicGold.TryGetValue(id, out var mine)) cfg.RelicGold[id] = mine = new Dictionary<uint, int>();
        mine[zone] = Math.Clamp(count, 0, GoldPerZone);
        cfg.Save();
    }

    // ---------------- The crystal's enemies ----------------

    /// <summary>Enemies this run couldn't find.</summary>
    public HashSet<uint> GaveUp { get; } = new();
    private ulong watched;
    private uint watchedName;
    private bool watchedFought;

    public bool Slain(uint nameId) => cfg.RelicKills.TryGetValue(Plugin.Player.ContentId, out var mine) && mine.Contains(nameId);

    public void SetSlain(uint nameId, bool slain)
    {
        var id = Plugin.Player.ContentId;
        if (id == 0) return;
        if (!cfg.RelicKills.TryGetValue(id, out var mine)) cfg.RelicKills[id] = mine = new HashSet<uint>();
        if (slain ? mine.Add(nameId) : mine.Remove(nameId)) cfg.Save();
    }

    /// <summary>Counts a wanted enemy that dies while you're fighting it, whether FateRunner or you chose it.</summary>
    private void WatchKill()
    {
        // Watched from the moment it's targeted: a single hit can kill it before the game says you're in combat.
        if (Plugin.Targets.Target is Dalamud.Game.ClientState.Objects.Types.IBattleNpc t && t.CurrentHp > 0 &&
            CrystalEnemies.Get(t.NameId) is { } e && e.Territory == Plugin.ClientState.TerritoryType)
        {
            if (watched != t.GameObjectId) watchedFought = false;
            watched = t.GameObjectId;
            watchedName = t.NameId;
        }
        if (watched == 0) return;
        watchedFought |= Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        if (Plugin.ObjectTable.SearchById(watched) is not Dalamud.Game.ClientState.Objects.Types.IBattleNpc mob) { watched = 0; return; }
        if (!mob.IsDead && mob.CurrentHp > 0) return;
        // Dead, but no fight seen yet: the combat flag may follow a moment later (the body stays a few seconds).
        if (!watchedFought) return;
        watched = 0;
        if (!QuestAccepted || !OnQuestJob || Slain(watchedName)) return;
        Plugin.Log.Debug($"Crystal enemy slain: {CrystalEnemies.Name(watchedName)} ({watchedName})");
        SetSlain(watchedName, true);
    }

    /// <summary>The crystal's enemies still to slay in a zone (none when hunting is off).</summary>
    public List<CrystalEnemy> EnemiesLeft(uint zone)
        => !cfg.HuntCrystalEnemies ? new()
         : CrystalEnemies.All.Where(e => e.Territory == zone && !Slain(e.NameId) && !GaveUp.Contains(e.NameId)).ToList();

    /// <summary>", 3/24 enemies" for Final Phantasm with hunting on.</summary>
    public string EnemyProgress(RelicStep step)
    {
        if (step != RelicStep.FinalPhantasm || !cfg.HuntCrystalEnemies) return "";
        var all = CrystalEnemies.All.Where(e => cfg.RelicZones.Contains(e.Territory)).ToList();
        return $", {all.Count(e => Slain(e.NameId))}/{all.Count} enemies";
    }

    private bool HuntingLeft(RelicStep step, uint zone) => step == RelicStep.FinalPhantasm && EnemiesLeft(zone).Count > 0;

    // ---------------- Progress ----------------

    public static string StepName(RelicStep step) => step switch
    {
        RelicStep.FinalPhantasm => "Final Phantasm",
        RelicStep.Demiatma => "Demiatma",
        _ => "Crystal Paste",
    };

    /// <summary>What's being counted, for "3 / 30 gold FATEs".</summary>
    public static string Unit(RelicStep step) => step switch
    {
        RelicStep.FinalPhantasm => "gold FATEs",
        RelicStep.Demiatma => "demiatma",
        _ => "Crystal Paste",
    };

    /// <summary>Progress in one zone, or null for a step that isn't counted per zone.</summary>
    public (int Have, int Need)? InZone(RelicStep step, uint zone) => step switch
    {
        RelicStep.FinalPhantasm => (Gold(zone), GoldPerZone),
        RelicStep.Demiatma => (Math.Min(DemiatmaPerZone, Game.ItemCount(ZoneItems.First(z => z.Territory == zone).Demiatma)), DemiatmaPerZone),
        _ => null,
    };

    /// <summary>Progress over the zones you ticked.</summary>
    public (int Have, int Need) Total(RelicStep step)
    {
        if (step == RelicStep.CrystalPaste) return (Game.ItemCount(CrystalPasteItem), cfg.CrystalPasteTarget);
        var have = 0;
        var need = 0;
        foreach (var z in Zones.Where(cfg.RelicZones.Contains))
            if (InZone(step, z) is { } p) { have += p.Have; need += p.Need; }
        return (have, need);
    }

    public bool Done(RelicStep step) => Total(step) is var (have, need) && have >= need && !Zones.Any(z => cfg.RelicZones.Contains(z) && HuntingLeft(step, z));

    /// <summary>Ticked zones that still need something and that you can get to.</summary>
    public List<uint> ZonesLeft(RelicStep step, int level)
        => Zones.Where(z => cfg.RelicZones.Contains(z) && FateZones.Attuned(z) && level >= FateZones.MinLevel(z) &&
                            (InZone(step, z) is not { } p || p.Have < p.Need || HuntingLeft(step, z))).ToList();

    /// <summary>Why this step can't be run now, or null.</summary>
    public string? CantStart(RelicStep step, int level)
    {
        if (step == RelicStep.FinalPhantasm)
        {
            if (!QuestAccepted)
                return "you don't have the quest \"Final Phantasm\" — accept it from Lydirceil in Phantom Village first.";
            if (!OnQuestJob) return $"\"Final Phantasm\" only progresses on the job you accepted it with — switch to {JobName(QuestJob)}.";
        }
        if (!Zones.Any(cfg.RelicZones.Contains)) return "no relic zones ticked — tick some under Zones.";
        if (Done(step)) return $"{StepName(step)}: already done in the zones you ticked.";
        if (ZonesLeft(step, level).Count == 0) return $"none of the ticked zones still needed is open to you (Lv{level} job, aetheryte attuned).";
        return null;
    }
}
