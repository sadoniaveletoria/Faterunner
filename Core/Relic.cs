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

    /// <summary>When the counts were last read from the Knowledge Crystal's window (this session).</summary>
    public DateTime? CrystalReadAt { get; private set; }

    /// <summary>While the Knowledge Crystal's window is open, take its counts: the game's own numbers win.</summary>
    private void ReadCrystal(Dalamud.Plugin.Services.IFramework _)
    {
        if (DateTime.UtcNow < nextRead) return;
        nextRead = DateTime.UtcNow.AddSeconds(0.5);
        try
        {
            foreach (var (zone, count) in CrystalReader.Read())
            {
                CrystalReadAt = DateTime.UtcNow;
                if (Gold(zone) != count) SetGold(zone, count);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Reading the Knowledge Crystal");
            nextRead = DateTime.UtcNow.AddMinutes(1);
        }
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

    public bool Done(RelicStep step) => Total(step) is var (have, need) && have >= need;

    /// <summary>Ticked zones that still need something and that you can get to.</summary>
    public List<uint> ZonesLeft(RelicStep step, int level)
        => Zones.Where(z => cfg.RelicZones.Contains(z) && FateZones.Attuned(z) && level >= FateZones.MinLevel(z) &&
                            (InZone(step, z) is not { } p || p.Have < p.Need)).ToList();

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
        if (Done(step)) return $"{StepName(step)}: the FATE part is already done in the zones you ticked.";
        if (ZonesLeft(step, level).Count == 0) return $"none of the ticked zones still needed is open to you (Lv{level} job, aetheryte attuned).";
        return null;
    }
}
