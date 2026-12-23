using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FateRunner.Data;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;

namespace FateRunner.Core;

/// <summary>
/// Reads Final Phantasm's gold-FATE counts out of the Knowledge Crystal's "Martial Memories" window. The game only has
/// them while that window is open, so this looks at whatever the window shows and says nothing otherwise.
/// </summary>
public static unsafe class CrystalReader
{
    private const string Window = "MKDRelicGrowth3"; // titled "Martial Memories" (Addon sheet 16561)
    private static Regex? goldLine;
    private static string lastLogged = "";

    /// <summary>The zones that share a page of the window.</summary>
    private static readonly uint[][] Pages = [[1187, 1188, 1189], [1190, 1191], [1192]];

    /// <summary>Only the page being shown: after turning a page, the window still holds the previous one's extra lines.</summary>
    public static Dictionary<uint, int> OnPage(Dictionary<uint, int> found)
    {
        if (found.Count == 0) return found;
        var page = Pages.First(p => p.Contains(found.Keys.First()));
        return found.Where(f => page.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
    }

    private static string lastRaw = "";

    /// <summary>
    /// Logs everything the window was given, once per change. How it marks a slain enemy isn't known yet; comparing the
    /// line before and after a kill shows it.
    /// </summary>
    private static void LogRaw(AtkUnitBase* addon)
    {
        var raw = string.Join(" ", Enumerable.Range(0, addon->AtkValuesCount).Select(i => $"{i}:{addon->AtkValues[i].Type}={addon->AtkValues[i].GetValueAsString()}"));
        if (raw == lastRaw) return;
        lastRaw = raw;
        Plugin.Log.Debug($"Knowledge Crystal raw: {raw}");
    }

    /// <summary>Gold FATEs per zone as the open window shows them; empty if it shows something else, null when closed.</summary>
    public static Dictionary<uint, int>? Read()
    {
        var addon = Game.Addon(Window);
        if (addon == null || !addon->IsReady) return null;
        LogRaw(addon);
        goldLine ??= GoldLine();
        var zones = Relic.Zones.Select(z => (z, FateZones.Name(z))).ToArray();

        // What the window was given to show (complete), else what's on screen.
        var values = Values(addon);
        var found = OnPage(Parse(values, goldLine, zones));
        var texts = new List<(float Y, string Text)>();
        if (found.Count == 0)
        {
            Texts(&addon->UldManager, texts, 0);
            found = OnPage(Parse(texts.OrderBy(t => t.Y).Select(t => t.Text).ToList(), goldLine, zones));
        }

        // Once per change, so a window that isn't understood can be looked at in /xllog.
        var log = found.Count > 0 ? string.Join(", ", found.Select(f => $"{FateZones.Name(f.Key)} {f.Value}"))
                                  : $"no FATE counts found. Values: [{string.Join(" | ", values)}] Texts: [{string.Join(" | ", texts.Select(t => t.Text))}]";
        if (log != lastLogged) { lastLogged = log; Plugin.Log.Debug($"Knowledge Crystal: {log}"); }
        return found;
    }

    /// <summary>
    /// Pairs each zone name with its "highest rating … 3/5" line: either every name is followed by its own line, or all
    /// the names come first and then as many lines. Anything else (say, a list scrolled halfway) gives nothing rather
    /// than a count on the wrong zone.
    /// </summary>
    public static Dictionary<uint, int> Parse(IReadOnlyList<string> lines, Regex gold, IReadOnlyList<(uint Id, string Name)> zones)
    {
        var names = new List<uint>();
        var counts = new List<int>();
        var paired = true; // every line so far came right after its own zone's name
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            var zone = zones.FirstOrDefault(z => string.Equals(z.Name, line, StringComparison.OrdinalIgnoreCase)).Id;
            if (zone != 0)
            {
                if (names.Contains(zone)) continue;
                if (names.Count != counts.Count) paired = false;
                else if (!paired) return new();
                names.Add(zone);
            }
            else if (gold.Match(line) is { Success: true } m)
            {
                counts.Add(int.Parse(m.Groups[1].Value));
                if (counts.Count > names.Count) return new();
            }
        }
        if (!paired && names.Count != counts.Count) return new();
        return names.Zip(counts).ToDictionary(p => p.First, p => p.Second);
    }

    /// <summary>The line's text in the game's language, with its two numbers as groups.</summary>
    private static Regex GoldLine()
    {
        var pattern = new StringBuilder();
        foreach (var part in Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.PhantomWeaponExTodoDetailTxt>().GetRow(4).Unknown0)
        {
            if (part.Type == ReadOnlySePayloadType.Text) pattern.Append(Regex.Escape(Encoding.UTF8.GetString(part.Body.Span)));
            else if (part.Type == ReadOnlySePayloadType.Macro && part.ExpressionCount > 0) pattern.Append(@"\s*(\d+)\s*");
        }
        Plugin.Log.Debug($"Knowledge Crystal line: {pattern}");
        return new Regex(pattern.ToString().Replace(@"\ \s*", @"\s*"));
    }

    private static List<string> Values(AtkUnitBase* addon)
    {
        var list = new List<string>();
        for (var i = 0; i < addon->AtkValuesCount; i++)
        {
            var v = &addon->AtkValues[i];
            if (v->Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && v->String.HasValue)
                list.Add(new ReadOnlySeStringSpan(v->String.AsSpan()).ExtractText());
        }
        return list;
    }

    private static void Texts(AtkUldManager* uld, List<(float, string)> into, int depth)
    {
        if (depth > 8) return;
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || !node->IsVisible()) continue;
            if (node->Type == NodeType.Text)
            {
                var text = new ReadOnlySeStringSpan(((AtkTextNode*)node)->NodeText.AsSpan()).ExtractText();
                if (text.Length > 0) into.Add((node->ScreenY, text));
            }
            else if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component is var component && component != null)
                Texts(&component->UldManager, into, depth + 1);
        }
    }
}
