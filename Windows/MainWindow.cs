using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FateRunner.Core;
using FateRunner.Data;

namespace FateRunner.Windows;

public sealed class MainWindow : Window
{
    private readonly Plugin p;
    private readonly string version;

    public MainWindow(Plugin plugin) : base("FateRunner###FateRunnerMain")
    {
        p = plugin;
        // Four parts when the last one is used (0.0.0.1), otherwise three (1.2.0).
        var v = typeof(Plugin).Assembly.GetName().Version;
        version = v == null ? "v?" : "v" + v.ToString(v.Revision > 0 ? 4 : 3);
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(480, 520), MaximumSize = new Vector2(900, 1400) };
        Size = new Vector2(540, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw() => Ui.PushWindowStyle();
    public override void PostDraw() => Ui.PopWindowStyle();

    public override void Draw()
    {
        var c = p.Config;
        var e = p.Engine;
        var changed = false;

        // ---- Header ----
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        Ui.Logo(ImGui.GetTextLineHeight() + 6);
        ImGui.SameLine(0, 8);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("FateRunner");
        ImGui.SameLine(0, 6);
        ImGui.TextColored(Ui.Muted, version);
        var chips = new[]
        {
            ("vnavmesh", p.Nav.IsAvailable, "Required — moving and flying."),
            ("Wrath", p.Wrath.IsAvailable, "Wrath Combo — does the fighting (Auto-Rotation)."),
            ("Lifestream", p.Lifestream.IsAvailable, "Optional — teleports."),
            ("BossMod", e.BossModLoaded, "Optional — its AI dodges mechanics while running (BossMod or BossMod Reborn)."),
        };
        var width = chips.Sum(ch => Ui.ChipWidth(ch.Item1)) + 6 * (chips.Length - 1);
        ImGui.SameLine();
        if (ImGui.GetCursorPosX() + width > right) ImGui.NewLine(); else ImGui.SetCursorPosX(right - width);
        for (var i = 0; i < chips.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, 6);
            Ui.Chip(chips[i].Item1, chips[i].Item2, $"{chips[i].Item1}: {(chips[i].Item2 ? "detected" : "not detected")}\n{chips[i].Item3}");
        }
        ImGui.Dummy(new Vector2(0, 2));

        DrawHero(c, e);
        DrawStats(c, e);
        changed |= DrawControls(c, e);

        // ---- Tabs ----
        var overview = e.Running || Plugin.ObjectTable.LocalPlayer != null ? e.Overview() : new List<FateEngine.FateRow>();
        var leveling = c.Goal == RunGoal.Leveling;
        var zoneCount = leveling ? e.LevelZones().Count
                      : c.Goal == RunGoal.Relic ? e.Relic.ZonesLeft(c.RelicStep, Game.JobLevel).Count
                      : (e.Running ? e.AutoZones : c.AutoPickGemZones) ? e.AutoGemZones(e.Running && e.Requester != null).Count : c.Zones.Count;
        Ui.TabStrip("##tabs", new[]
        {
            ("FATEs here", overview.Count(r => !r.Skipped).ToString()),
            ("Zones", zoneCount.ToString()),
            ("Which FATEs", ""),
            ("Travel & combat", ""),
        }, ref tab);

        ImGui.BeginChild("tabbody", new Vector2(-1, -1), false);
        switch (tab)
        {
            case 0: DrawFatesHere(overview); break;
            case 1: changed |= DrawZones(c, e); break;
            case 2: changed |= DrawWhichFates(c); break;
            default: changed |= DrawTravel(c, e); break;
        }
        ImGui.EndChild();

        if (changed) c.Save();
    }

    private int tab;

    // ---------------- Hero: ring + phase + current FATE ----------------

    private void DrawHero(Configuration c, FateEngine e)
    {
        Ui.BeginPanel(0, Ui.HeroBg, Ui.HeroEdge);
        var inner = Ui.AvailX();
        const float radius = 56f;

        var goal = e.Running ? e.Goal : c.Goal;
        if (goal == RunGoal.Leveling)
        {
            var lv = Game.JobLevel;
            var target = e.Running ? e.Target : c.LevelTarget;
            var from = e.Running ? e.LevelAtStart : lv;
            var frac = target <= from ? (lv >= target ? 1f : 0f) : Ui.Clamp01((lv - from) / (float)(target - from));
            Ui.ProgressRing(frac, radius, $"Lv{lv}", $"to Lv{target}", 0, new Vector4(0.26f, 0.76f, 0.35f, 1f), Ui.Good);
        }
        else if (goal == RunGoal.Relic)
        {
            var step = e.Running ? e.RelicStep : c.RelicStep;
            var (have, need) = e.Relic.Total(step);
            Ui.ProgressRing(have / (float)Math.Max(1, need), radius, $"{have:N0}", $"of {need:N0}");
        }
        else
        {
            var gems = Game.Gemstones;
            var target = goal == RunGoal.Gemstones ? (e.Running ? e.Target : c.GemstoneTarget) : Game.GemstoneCap;
            Ui.ProgressRing(gems / (float)Math.Max(1, target), radius, $"{gems:N0}", $"of {target:N0}", Ui.IconOfItem(Game.BicolorGemstone));
        }

        ImGui.SameLine(0, 14);
        ImGui.BeginGroup();
        var right = inner - radius * 2 - 14;
        var (phase, color) = Ui.PhaseLabel(e.Phase, e.Running);
        Ui.PhasePill(phase, color);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + right);
        ImGui.TextColored(Ui.Muted, StatusLine(c, e));
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 1));
        if (e.Running && e.Current is { } f)
        {
            Ui.FateCard(f, Fates.SyncedTo(f.Id), right, false);
            if (Ui.MiniButton("Skip this FATE##skip")) e.SkipCurrentFate(false);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Leave it and pick another FATE (it can come back later).");
            ImGui.SameLine(0, 6);
            if (Ui.MiniButton("Too big — never again##skipgb")) e.SkipCurrentFate(true);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Leave it and add it to the group bosses, so it's always skipped (Which FATEs → Group bosses).");
        }
        else
        {
            var zone = (uint)Plugin.ClientState.TerritoryType;
            var hint = e.Running ? "Looking for a FATE…"
                     : FateZones.Get(zone) != null ? $"In {FateZones.Name(zone)} — press Start to run FATEs."
                     : "Press Start: it travels to a FATE zone for you.";
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + right);
            ImGui.TextColored(Ui.Dim, hint);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndGroup();
        Ui.EndPanel();
    }

    private string StatusLine(Configuration c, FateEngine e)
    {
        if (!e.Running) return e.Phase is RunPhase.Done or RunPhase.Failed ? e.Status : "Not running.";
        var extras = new List<string>();
        if (c.UseWrath && p.Wrath.IsAvailable) extras.Add("Wrath on");
        if (c.UseBossModAi && e.BossModLoaded) extras.Add($"{e.BossModName} AI on");
        if (e.PartyNote != "") extras.Add(e.PartyNote);
        if (e.Requester != null) extras.Add($"for {e.Requester}");
        return extras.Count == 0 ? e.Status : $"{e.Status} · {string.Join(" · ", extras)}";
    }

    // ---------------- Stat strip ----------------

    private void DrawStats(Configuration c, FateEngine e)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        var w = (avail - 8 * 3) / 4f;
        var active = e.Running || e.FatesDone > 0;
        var mins = active ? Math.Max(1, (DateTime.UtcNow - e.StartedAt).TotalMinutes) : 0;
        var leveling = (e.Running ? e.Goal : c.Goal) == RunGoal.Leveling;
        var gained = Game.Gemstones - e.GemsAtStart;

        Ui.StatBox(active ? e.FatesDone.ToString() : "—", "FATEs done", w);
        ImGui.SameLine(0, 8);
        if (leveling)
            Ui.StatBox(active ? $"+{Math.Max(0, Game.JobLevel - e.LevelAtStart)}" : "—", "levels", w, active ? Ui.Good : null);
        else
            Ui.StatBox(active ? $"{(gained >= 0 ? "+" : "")}{gained:N0}" : "—", "gemstones", w, active && gained > 0 ? Ui.Good : null);
        ImGui.SameLine(0, 8);
        if (leveling)
            Ui.StatBox(active ? $"{e.FatesDone / mins * 60:0.#}/h" : "—", "FATE rate", w);
        else
            Ui.StatBox(active ? $"{gained / mins * 60:N0}/h" : "—", "gem rate", w);
        ImGui.SameLine(0, 8);
        Ui.StatBox(active ? RunTime(DateTime.UtcNow - e.StartedAt) : "—", "run time", w);
    }

    private static string RunTime(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:D2}m" : $"{(int)t.TotalMinutes}m";

    // ---------------- Start / mode / target ----------------

    private static readonly RunGoal[] Modes = { RunGoal.Gemstones, RunGoal.Endless, RunGoal.Leveling, RunGoal.Relic };
    private static readonly string[] ModeNames = { "Gem goal", "Endless", "Leveling", "Relic" };

    private bool DrawControls(Configuration c, FateEngine e)
    {
        var changed = false;
        var h = ImGui.GetFrameHeight() + 10;
        ImGui.Dummy(new Vector2(0, 1));
        if (e.Running)
        {
            if (Ui.BigButton("##stop", "Stop", new Vector4(0.886f, 0.314f, 0.29f, 1f), new Vector2(128, h))) e.Stop("Stopped");
        }
        else if (Ui.BigButton("##start", "Start", new Vector4(0.263f, 0.765f, 0.353f, 1f), new Vector2(128, h)))
        {
            if (e.Start(c.Goal, c.Goal == RunGoal.Leveling ? c.LevelTarget : c.GemstoneTarget, null) is { } why) Plugin.Chat.PrintError($"[FateRunner] {why}");
        }
        ImGui.SameLine(0, 10);
        var mode = Array.IndexOf(Modes, c.Goal);
        if (mode < 0) mode = 0;
        if (e.Running) ImGui.BeginDisabled();
        if (Ui.Segmented("##mode", ModeNames, ref mode, ImGui.GetContentRegionAvail().X, h)) { c.Goal = Modes[mode]; changed = true; }
        if (e.Running) ImGui.EndDisabled();
        if (e.Running && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Stop to change the mode.");

        // Target + cap on one line.
        ImGui.Dummy(new Vector2(0, 1));
        var rowStart = ImGui.GetCursorPosX();
        var full = ImGui.GetContentRegionAvail().X;
        ImGui.AlignTextToFramePadding();
        if (c.Goal == RunGoal.Gemstones)
        {
            ImGui.TextColored(Ui.Muted, "Stop at");
            ImGui.SameLine();
            var t = c.GemstoneTarget;
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputInt("##target", ref t, 50, 250)) { c.GemstoneTarget = Math.Clamp(t, 1, Game.GemstoneCap); changed = true; }
            ImGui.SameLine();
            ImGui.TextColored(Ui.Muted, "gemstones");
        }
        else if (c.Goal == RunGoal.Leveling)
        {
            ImGui.TextColored(Ui.Muted, $"Your job is Lv{Game.JobLevel}. Level up to");
            ImGui.SameLine();
            var t = c.LevelTarget;
            ImGui.SetNextItemWidth(100);
            if (ImGui.InputInt("##lvtarget", ref t, 1, 5)) { c.LevelTarget = Math.Clamp(t, 2, 100); changed = true; }
        }
        else if (c.Goal == RunGoal.Relic)
            changed |= DrawRelic(c, e);
        else
            ImGui.TextColored(Ui.Muted, "Runs until you press Stop.");

        if (c.Goal is RunGoal.Gemstones or RunGoal.Endless)
        {
            var label = $"Stop before cap ({Game.GemstoneCap - c.CapMargin:N0})";
            var w = ImGui.GetTextLineHeight() * 1.9f + 8 + ImGui.CalcTextSize(label).X;
            ImGui.SameLine();
            var x = rowStart + full - w;
            if (x > ImGui.GetCursorPosX()) ImGui.SetCursorPosX(x); else ImGui.NewLine();
            var cap = c.StopNearCap;
            if (Ui.Toggle(label, ref cap)) { c.StopNearCap = cap; changed = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("FATE rewards past the 1,500 cap are lost — it stops so you can spend them.");
        }
        ImGui.Dummy(new Vector2(0, 2));
        return changed;
    }

    private static readonly RelicStep[] RelicSteps = { RelicStep.FinalPhantasm, RelicStep.Demiatma, RelicStep.CrystalPaste };

    /// <summary>Relic mode: which step, and what it needs.</summary>
    private static bool DrawRelic(Configuration c, FateEngine e)
    {
        var changed = false;
        var i = Math.Max(0, Array.IndexOf(RelicSteps, c.RelicStep));
        if (e.Running) ImGui.BeginDisabled();
        if (Ui.Segmented("##relicstep", RelicSteps.Select(Relic.StepName).ToArray(), ref i, ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight() + 4))
        { c.RelicStep = RelicSteps[i]; changed = true; }
        if (e.Running) ImGui.EndDisabled();

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        switch (c.RelicStep)
        {
            case RelicStep.FinalPhantasm:
                ImGui.TextColored(Ui.Muted, $"{Relic.GoldPerZone} FATEs at the highest rating in each Dawntrail zone. Open your Knowledge Crystal and look at each zone's field operations " +
                                            "to load your progress; gold ratings are added from then on. Its enemies are hunted between FATEs. The duties are yours to do.");
                if (Plugin.ObjectTable.LocalPlayer != null)
                {
                    if (!Relic.QuestAccepted) ImGui.TextColored(Ui.Warn, "You don't have the quest \"Final Phantasm\" right now.");
                    else if (!Relic.OnQuestJob) ImGui.TextColored(Ui.Warn, $"Switch to {Relic.JobName(Relic.QuestJob)}: only the job you accepted the quest with makes progress.");
                }
                if (!e.Relic.RatingsWork) ImGui.TextColored(Ui.Bad, "FATE ratings can't be read (see /xllog), so gold FATEs won't be counted for you.");
                break;
            case RelicStep.Demiatma:
                ImGui.TextColored(Ui.Muted, $"{Relic.DemiatmaPerZone} demiatma from each Dawntrail zone. They're random drops, so this can take a lot of FATEs.");
                break;
            default:
                ImGui.TextColored(Ui.Muted, "Crystal Paste from FATEs in any ticked Dawntrail zone. Lower the target by what you've already handed in.");
                break;
        }
        ImGui.PopTextWrapPos();
        if (c.RelicStep == RelicStep.CrystalPaste)
        {
            var t = c.CrystalPasteTarget;
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputInt("held, then stop##paste", ref t, 50, 100)) { c.CrystalPasteTarget = Math.Clamp(t, 1, 9999); changed = true; }
        }
        return changed;
    }

    // ---------------- Tab: FATEs here ----------------

    private void DrawFatesHere(List<FateEngine.FateRow> rows)
    {
        ImGui.Dummy(new Vector2(0, 2));
        var zone = (uint)Plugin.ClientState.TerritoryType;
        if (rows.Count == 0)
        {
            ImGui.TextColored(Ui.Muted, FateZones.Get(zone) != null
                ? $"No FATEs up in {FateZones.Name(zone)} right now."
                : "You're not in a FATE zone. Press Start and it goes to one, or teleport to a zone to see its FATEs here.");
            return;
        }
        var w = ImGui.GetContentRegionAvail().X;
        foreach (var r in rows)
        {
            Ui.FateListRow(r, w);
            ImGui.Dummy(new Vector2(0, 0));
        }
    }

    // ---------------- Tab: Zones ----------------

    private bool DrawZones(Configuration c, FateEngine e)
    {
        var changed = false;
        var level = Game.JobLevel;
        var here = (uint)Plugin.ClientState.TerritoryType;
        var leveling = c.Goal == RunGoal.Leveling;
        var relic = c.Goal == RunGoal.Relic;
        ImGui.Dummy(new Vector2(0, 2));
        if (!leveling && !relic)
        {
            var ap = c.AutoPickGemZones;
            if (Ui.Toggle("Pick gemstone zones for me", ref ap,
                          "Farms every Shadowbringers, Endwalker and Dawntrail zone your job's level allows and you've attuned to, " +
                          "starting where you are, highest level first. Runs started by CraftBuddy always do this."))
            { c.AutoPickGemZones = ap; changed = true; }
        }
        // While a run is going, show the zones it's really using (a CraftBuddy run always picks its own).
        var autoGems = !leveling && !relic && (e.Running ? e.AutoZones : c.AutoPickGemZones);
        var auto = leveling || autoGems; // tiles show FateRunner's picks
        var requested = e.Running && e.Requester != null; // another plugin's run always picks its own zones
        var picks = leveling ? e.LevelZones() : autoGems ? e.AutoGemZones(requested) : new List<uint>();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        if (leveling)
            ImGui.TextColored(Ui.Muted, picks.Count > 0
                ? $"Leveling at Lv{level}: {FateZones.Name(picks[0])} first" + (picks.Count > 1 ? $", then {string.Join(", ", picks.Skip(1).Take(3).Select(FateZones.Name))}" : "") + ". It moves up as you level. Click a zone to leave it out."
                : $"No zone to use for Lv{level}. Attune to that zone's aetheryte, or click a turned-off zone to use it again.");
        else if (relic)
            ImGui.TextColored(Ui.Muted, "Click zones to use or leave out. It does each ticked zone until that zone has what the step needs.");
        else if (autoGems)
            ImGui.TextColored(Ui.Muted, picks.Count > 0
                ? $"Lv{level}: farms {picks.Count} zone{(picks.Count == 1 ? "" : "s")}, {FateZones.Name(picks[0])} first." + (requested ? "" : " Click a zone to leave it out.")
                : level < 70 ? $"Your job is Lv{level} — gemstone FATEs start at Lv70 (Shadowbringers)."
                             : "No gemstone zone to use — attune to an aetheryte in a Shadowbringers, Endwalker or Dawntrail zone, or click a turned-off one.");
        else
            ImGui.TextColored(Ui.Muted, "Click zones to farm. Only Shadowbringers onward pays Bicolor Gemstones.");
        ImGui.PopTextWrapPos();

        var avail = ImGui.GetContentRegionAvail().X;
        var tileW = (avail - 8) / 2f;
        var chosen = relic ? c.RelicZones : c.Zones;
        foreach (var expansion in FateZones.Expansions)
        {
            var zones = FateZones.Zones.Where(z => z.Expansion == expansion && (relic ? Relic.Zones.Contains(z.Territory) : leveling || z.Gemstones)).ToArray();
            if (zones.Length == 0) continue;
            if (leveling && !zones.Any(z => z.MinLevel <= level + 10 && z.MaxLevel >= level - 12)) continue;

            ImGui.Dummy(new Vector2(0, 4));
            var rowStart = ImGui.GetCursorPosX();
            Ui.ExpansionHeader(expansion, leveling
                ? $"Lv{zones.Min(z => z.MinLevel)}–{zones.Max(z => z.MaxLevel)}"
                : $"{zones.Count(z => auto ? picks.Contains(z.Territory) : chosen.Contains(z.Territory))} / {zones.Length}");
            if (!auto)
            {
                var bw = Ui.MiniButtonWidth("All") + Ui.MiniButtonWidth("None") + 5;
                ImGui.SameLine();
                ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), rowStart + avail - bw));
                if (Ui.MiniButton($"All##{expansion}")) { foreach (var z in zones) chosen.Add(z.Territory); changed = true; }
                ImGui.SameLine(0, 5);
                if (Ui.MiniButton($"None##{expansion}")) { foreach (var z in zones) chosen.Remove(z.Territory); changed = true; }
            }
            ImGui.Dummy(new Vector2(0, 1));

            var color = Ui.ExpansionColor(expansion);
            for (var i = 0; i < zones.Length; i++)
            {
                var z = zones[i];
                if (i % 2 == 1) ImGui.SameLine(0, 8);
                var attuned = FateZones.Attuned(z.Territory);
                var tooLow = level < z.MinLevel;
                var off = auto && !requested && c.AutoZonesOff.Contains(z.Territory);
                var need = relic ? e.Relic.InZone(c.RelicStep, z.Territory) : null;
                var note = !attuned ? "not attuned" : tooLow ? $"needs Lv{z.MinLevel}" : off ? "turned off"
                         : need is { } n ? (n.Have >= n.Need ? $"done ({n.Have}/{n.Need})" : $"{n.Have}/{n.Need}") + EnemyNote(c, e, z.Territory) : null;
                var selected = auto ? picks.Contains(z.Territory) : chosen.Contains(z.Territory);
                var active = e.Running && e.TargetZone == z.Territory;
                if (Ui.ZoneTile($"##zone{z.Territory}", FateZones.Name(z.Territory), $"Lv{z.MinLevel}–{z.MaxLevel}", note, color,
                                selected, attuned && !tooLow, here == z.Territory, active, tileW))
                    changed |= ToggleZone(c, z.Territory, auto, autoGems && requested, selected, chosen);
                if (i % 2 == 1 || i == zones.Length - 1) ImGui.Dummy(new Vector2(0, 0));
            }
        }

        if (relic && c.RelicStep == RelicStep.FinalPhantasm) changed |= DrawGoldCounts(c, e);

        ImGui.Dummy(new Vector2(0, 6));
        Ui.BeginPanel();
        changed |= Flag("Hop to the next zone when this one runs dry", c.HopZones, v => c.HopZones = v);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "Wait before hopping");
        ImGui.SameLine();
        var wait = c.EmptyZoneWaitSeconds;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("s##wait", ref wait, 15, 60)) { c.EmptyZoneWaitSeconds = Math.Clamp(wait, 5, 900); changed = true; }
        Ui.EndPanel();
        return changed;
    }

    /// <summary>A zone tile was clicked: use the zone, or leave it out.</summary>
    private static bool ToggleZone(Configuration c, uint zone, bool auto, bool locked, bool selected, HashSet<uint> chosen)
    {
        if (locked) return false; // another plugin's run always uses every zone
        if (auto)
        {
            if (c.AutoZonesOff.Remove(zone)) return true;
            return selected && c.AutoZonesOff.Add(zone); // a zone it wouldn't use at your level has nothing to turn off
        }
        if (!chosen.Remove(zone)) chosen.Add(zone);
        return true;
    }

    /// <summary>" · 2/4 enemies" on a Final Phantasm zone tile.</summary>
    private static string EnemyNote(Configuration c, FateEngine e, uint zone)
    {
        if (c.RelicStep != RelicStep.FinalPhantasm || !c.HuntCrystalEnemies) return "";
        var here = CrystalEnemies.All.Where(x => x.Territory == zone).ToList();
        return $" · {here.Count(x => e.Relic.Slain(x.NameId))}/{here.Count} enemies";
    }

    /// <summary>Final Phantasm per zone: gold FATEs and slain enemies, editable to match the Knowledge Crystal.</summary>
    private static bool DrawGoldCounts(Configuration c, FateEngine e)
    {
        ImGui.Dummy(new Vector2(0, 6));
        Ui.BeginPanel();
        Ui.CardTitle("Knowledge Crystal progress");
        var changed = Flag("Hunt its enemies between FATEs", c.HuntCrystalEnemies, v => c.HuntCrystalEnemies = v,
                           "Flies round the places they're usually found and slays one of each. FATEs come first, unless an enemy it needs is already close by.");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Ui.AvailX());
        ImGui.TextColored(Ui.Muted, "This fills in when you open the crystal and click through its three Field Operations lists. " +
                                    "After that, gold FATEs and slain enemies are counted as you go.");
        ImGui.PopTextWrapPos();
        if (Ui.MiniButton("Open Knowledge Crystal") && !Relic.OpenCrystal())
            Plugin.Chat.PrintError("[FateRunner] Can't use the Knowledge Crystal right now — open it from your key items.");
        foreach (var z in Relic.Zones)
        {
            var have = e.Relic.InZone(RelicStep.FinalPhantasm, z)?.Have ?? 0;
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputInt($"of {Relic.GoldPerZone}  {FateZones.Name(z)}##gold{z}", ref have, 1, 1)) e.Relic.SetGold(z, have);
            if (e.Relic.ReadAt.TryGetValue(z, out var at))
            {
                ImGui.SameLine();
                ImGui.TextColored(Ui.Good, $"read from crystal {at.ToLocalTime():t}");
            }
            var col = ImGui.GetCursorPosX() + Ui.AvailX() / 2;
            var i = 0;
            foreach (var enemy in CrystalEnemies.All.Where(x => x.Territory == z))
            {
                if (i++ % 2 == 1) ImGui.SameLine(col);
                var slain = e.Relic.Slain(enemy.NameId);
                if (ImGui.Checkbox($"{CrystalEnemies.Name(enemy.NameId)}##slain{enemy.NameId}", ref slain)) e.Relic.SetSlain(enemy.NameId, slain);
            }
        }
        Ui.EndPanel();
        return changed;
    }

    // ---------------- Tab: Which FATEs ----------------

    private bool DrawWhichFates(Configuration c)
    {
        var changed = false;
        ImGui.Dummy(new Vector2(0, 2));
        Ui.BeginPanel();
        Ui.CardTitle("FATE types");
        var col = ImGui.GetCursorPosX() + Ui.AvailX() / 2;
        changed |= KindFlag(FateKind.Kill, "Kill enemies", c.DoKill, v => c.DoKill = v, "Slay the listed enemies.");
        ImGui.SameLine(col); changed |= KindFlag(FateKind.Boss, "Bosses", c.DoBoss, v => c.DoBoss = v, "Notorious monsters.");
        changed |= KindFlag(FateKind.HandIn, "Hand-ins", c.DoHandIn, v => c.DoHandIn = v, "Collect the items enemies drop (or that lie around) and hand them to the FATE's NPC.");
        ImGui.SameLine(col); changed |= KindFlag(FateKind.Escort, "Escorts", c.DoEscort, v => c.DoEscort = v, "Follow and protect the NPC.");
        changed |= KindFlag(FateKind.Defend, "Defend", c.DoDefend, v => c.DoDefend = v, "Fend off waves attacking a spot or NPC.");
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        Ui.BeginPanel();
        Ui.CardTitle("Choosing");
        changed |= Flag("Start FATEs that wait for an NPC", c.StartNpcFates, v => c.StartNpcFates = v, "Talk to the NPC that begins FATEs waiting to start.");
        changed |= Flag("Prefer bonus FATEs", c.PreferBonus, v => c.PreferBonus = v, "FATEs with the bonus icon go first.");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "Skip with less time left than");
        ImGui.SameLine();
        var secs = c.MinSecondsLeft;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("s##secs", ref secs, 15, 60)) { c.MinSecondsLeft = Math.Clamp(secs, 0, 900); changed = true; }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "Skip when already past");
        ImGui.SameLine();
        var prog = c.SkipAboveProgress;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderInt("##prog", ref prog, 50, 100, "%d%%")) { c.SkipAboveProgress = prog; changed = true; }
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        changed |= DrawGroupBosses(c);

        ImGui.Dummy(new Vector2(0, 4));
        Ui.Note("Level sync is always on: it syncs inside the ring before attacking (un-synced, a FATE pays nothing).", Ui.Good);
        return changed;
    }

    private string? forgetBoss;

    private bool DrawGroupBosses(Configuration c)
    {
        var changed = false;
        Ui.BeginPanel();
        Ui.CardTitle("Group bosses");
        changed |= Flag("Skip bosses that need a group", c.SkipGroupBosses, v => c.SkipGroupBosses = v,
                        "World-boss FATEs you can't solo: each expansion's world bosses, any other boss FateRunner finds far too big once " +
                        "it's synced in the ring, and any you mark with \"Too big — never again\". They're skipped by name, without flying there.");
        if (c.SkipGroupBosses)
        {
            changed |= Flag("Join anyway when other players are on it", c.JoinGroupBossWithPlayers, v => c.JoinGroupBossWithPlayers = v,
                            "A group boss is fine to join when a crowd is already fighting it.");
            if (c.JoinGroupBossWithPlayers)
            {
                ImGui.SameLine();
                var n = c.GroupBossPlayers;
                ImGui.SetNextItemWidth(100);
                if (ImGui.InputInt("players##gbp", ref n, 1, 5)) { c.GroupBossPlayers = Math.Clamp(n, 1, 50); changed = true; }
            }

            ImGui.Dummy(new Vector2(0, 2));
            ImGui.TextColored(Ui.Muted, $"Always skipped: {GroupBossFates.Known.Length} world-boss FATEs");
            Ui.Help("Each expansion's world bosses, plus other big notorious monsters:\n" +
                    string.Join("\n", GroupBossFates.Known.Select(k => $"{k.Expansion}: {k.Name} ({k.Boss})")));
            if (c.GroupBosses.Count == 0)
                ImGui.TextColored(Ui.Dim, "Other bosses too big to solo are added here when FateRunner meets them, or when you press \"Too big — never again\".");
            else
            {
                ImGui.TextColored(Ui.Muted, $"Also skipped ({c.GroupBosses.Count}) — click one to do it again:");
                // Chips that wrap onto the next line when the row is full.
                var rowRight = ImGui.GetCursorScreenPos().X + Ui.AvailX();
                var first = true;
                foreach (var name in c.GroupBosses.OrderBy(x => x))
                {
                    var label = $"{name}  ×##gb{name}";
                    if (!first && ImGui.GetItemRectMax().X + 6 + Ui.MiniButtonWidth(label) <= rowRight) ImGui.SameLine(0, 6);
                    first = false;
                    if (Ui.MiniButton(label)) forgetBoss = name;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Stop skipping {name}");
                }
            }
            if (forgetBoss != null) { c.GroupBosses.Remove(forgetBoss); forgetBoss = null; changed = true; }
        }
        Ui.EndPanel();
        return changed;
    }

    private static bool KindFlag(FateKind kind, string label, bool value, Action<bool> set, string help)
    {
        var size = ImGui.GetTextLineHeight() + 4;
        var pos = ImGui.GetCursorScreenPos();
        Ui.KindBadgeAt(ImGui.GetWindowDrawList(), pos + new Vector2(0, (ImGui.GetTextLineHeightWithSpacing() - size) / 2 - 1), size, kind);
        ImGui.Dummy(new Vector2(size, ImGui.GetTextLineHeightWithSpacing()));
        ImGui.SameLine(0, 8);
        return Flag(label, value, set, help);
    }

    // ---------------- Tab: Travel & combat ----------------

    private bool DrawTravel(Configuration c, FateEngine e)
    {
        var changed = false;
        ImGui.Dummy(new Vector2(0, 2));
        Ui.BeginPanel();
        Ui.CardTitle("Party");
        changed |= Flag("Stay with the party leader", c.StayWithLeader, v => c.StayWithLeader = v,
                        "Turn this on and press Start on both sides. The leader's FateRunner picks the zones, FATEs and enemies and waits up to a minute for the others; everyone else's does the same content.");
        if (c.StayWithLeader)
            Ui.Note(Plugin.Party.Length < 2 ? "Not in a party right now." : "It goes by the leader's relic progress. To catch up on yours, become the party leader.", Ui.Muted);
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        Ui.BeginPanel();
        Ui.CardTitle("Getting there");
        var col = ImGui.GetCursorPosX() + Ui.AvailX() / 2;
        changed |= Flag("Use mount", c.UseMount, v => c.UseMount = v);
        ImGui.SameLine(col); changed |= Flag("Fly where unlocked", c.Fly, v => c.Fly = v);
        changed |= Flag("Teleport with Lifestream", c.PreferLifestream, v => c.PreferLifestream = v, "Otherwise the game's own teleport.");
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        Ui.BeginPanel();
        Ui.CardTitle("Fighting");
        changed |= Flag("Use Wrath Combo", c.UseWrath, v => c.UseWrath = v, "Takes Wrath's Auto-Rotation over while running and puts it back afterwards. Your job needs its combos enabled in Wrath's Auto-Mode.");
        changed |= Flag($"Turn on {e.BossModName} AI", c.UseBossModAi, v => c.UseBossModAi = v,
                        e.BossModLoaded ? "Dodges AoEs and mechanics while running; turned off again when FateRunner stops." : "Neither BossMod nor BossMod Reborn is loaded.");
        var melee = c.MeleeRange;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderFloat("Melee range", ref melee, 1f, 5f, "%.1f y")) { c.MeleeRange = melee; changed = true; }
        var ranged = c.RangedRange;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderFloat("Ranged range", ref ranged, 5f, 25f, "%.0f y")) { c.RangedRange = ranged; changed = true; }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "If knocked out, wait for a raise");
        ImGui.SameLine();
        var death = c.ReturnAfterDeathSeconds;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("s##death", ref death, 5, 30)) { c.ReturnAfterDeathSeconds = Math.Clamp(death, 0, 300); changed = true; }
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        Ui.BeginPanel();
        Ui.CardTitle("Chocobo companion");
        changed |= Flag("Keep my chocobo out", c.AutoChocobo, v => c.AutoChocobo = v,
                        "Summons it with Gysahl Greens when it's away (out of combat, on the ground) and feeds it again before it leaves.");
        if (c.AutoChocobo)
        {
            var stances = new[] { ChocoboStance.Healer, ChocoboStance.Attacker, ChocoboStance.Defender, ChocoboStance.FreeStance };
            var names = new[] { "Healer", "Attacker", "Defender", "Free" };
            var si = Math.Max(0, Array.IndexOf(stances, c.ChocoboStance));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Muted, "Stance");
            ImGui.SameLine();
            if (Ui.Segmented("##stance", names, ref si, Ui.AvailX(), ImGui.GetFrameHeight() + 4)) { c.ChocoboStance = stances[si]; changed = true; }
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Muted, "Feed again when less than");
            ImGui.SameLine();
            var mins = c.ChocoboRefreshSeconds / 60;
            ImGui.SetNextItemWidth(100);
            if (ImGui.InputInt("min left##choco", ref mins, 1, 5)) { c.ChocoboRefreshSeconds = Math.Clamp(mins, 0, 25) * 60; changed = true; }
            var greens = Chocobo.Greens;
            var left = Chocobo.TimeLeft;
            Ui.Note(Chocobo.IsOut ? $"Out · {(int)left / 60}:{(int)left % 60:D2} left · {greens} Gysahl Greens" : $"Not out · {greens} Gysahl Greens",
                    greens == 0 ? Ui.Bad : Chocobo.IsOut ? Ui.Good : Ui.Muted);
        }
        Ui.EndPanel();

        ImGui.Dummy(new Vector2(0, 4));
        Ui.BeginPanel();
        Ui.CardTitle("Display");
        changed |= Flag("Show the overlay while running", c.ShowOverlay, v => c.ShowOverlay = v);
        Ui.EndPanel();
        return changed;
    }

    private static bool Flag(string label, bool value, Action<bool> set, string? help = null)
    {
        var v = value;
        if (!Ui.Toggle(label, ref v, help)) return false;
        set(v);
        return true;
    }
}
