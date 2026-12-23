using System;
using System.Collections.Generic;
using System.Linq;
using FateRunner.Data;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace FateRunner.Core;

/// <summary>
/// Reads Final Phantasm's progress (gold FATEs and slain enemies per zone) out of the Knowledge Crystal's "Martial
/// Memories" window. The game only has it while that window is open, so this looks at whatever the window shows and says
/// nothing otherwise.
/// </summary>
public static unsafe class CrystalReader
{
    private const string Window = "MKDRelicGrowth3"; // titled "Martial Memories" (Addon sheet 16561)

    // What the window is given to show: value 19 is the number of lines on this page, and from 20 on each line takes 7:
    // text, (unused), have, need, done, zone (PlaceName row), (unused). Lines past the count are left from another page.
    private const int LineCount = 19, FirstLine = 20, LineSize = 7;

    private static Dictionary<uint, uint>? places;
    private static string lastRaw = "", lastLogged = "";

    /// <summary>One zone's progress as the window shows it.</summary>
    public sealed record ZoneProgress(int Gold, HashSet<uint> Slain);

    /// <summary>Progress per zone as the open window shows it; empty if it shows something else, null when closed.</summary>
    public static Dictionary<uint, ZoneProgress>? Read()
    {
        var addon = Game.Addon(Window);
        if (addon == null || !addon->IsReady) return null;
        var values = Enumerable.Range(0, addon->AtkValuesCount).Select(i => addon->AtkValues[i].GetValueAsString()).ToList();
        places ??= Relic.Zones.ToDictionary(FateZones.PlaceName, z => z);
        var found = Decode(values, places, CrystalEnemies.Name);

        // Once per change, so a window that isn't understood can be looked at in /xllog.
        var raw = string.Join(" ", values.Select((v, i) => $"{i}:{addon->AtkValues[i].Type}={v}"));
        if (raw != lastRaw) { lastRaw = raw; Plugin.Log.Debug($"Knowledge Crystal raw: {raw}"); }
        var log = found.Count == 0 ? "no zones on this page"
            : string.Join(", ", found.Select(f => $"{FateZones.Name(f.Key)} {f.Value.Gold} gold, {f.Value.Slain.Count} slain"));
        if (log != lastLogged) { lastLogged = log; Plugin.Log.Debug($"Knowledge Crystal: {log}"); }
        return found;
    }

    /// <summary>
    /// Turns the window's values into progress per zone. A zone whose lines aren't the expected one FATE line and four
    /// enemies is left out rather than guessed at.
    /// </summary>
    public static Dictionary<uint, ZoneProgress> Decode(IReadOnlyList<string> values, IReadOnlyDictionary<uint, uint> zoneOfPlace, Func<uint, string> enemyName)
    {
        var result = new Dictionary<uint, ZoneProgress>();
        if (values.Count <= LineCount || !int.TryParse(values[LineCount], out var count) || count < 0) return result;
        var lines = new List<(uint Zone, string Text, int Have, int Need, bool Done)>();
        for (var i = 0; i < count; i++)
        {
            var at = FirstLine + i * LineSize;
            if (at + LineSize > values.Count) return result;
            if (!uint.TryParse(values[at + 5], out var place) || !zoneOfPlace.TryGetValue(place, out var zone)) continue;
            if (!int.TryParse(values[at + 2], out var have) || !int.TryParse(values[at + 3], out var need)) continue;
            lines.Add((zone, values[at] ?? "", have, need, values[at + 4] == "True"));
        }
        foreach (var zone in lines.GroupBy(l => l.Zone))
        {
            var fates = zone.Where(l => l.Need == Relic.GoldPerZone).ToList();
            var kills = zone.Where(l => l.Need == 1).ToList();
            var enemies = CrystalEnemies.All.Where(e => e.Territory == zone.Key).Select(e => e.NameId).ToList();
            if (fates.Count != 1 || kills.Count != enemies.Count) continue;

            // Each enemy's line by its name; where names are written differently in a sentence, by the game's own order.
            var byName = enemies.Select(id => kills.FindIndex(k => k.Text.Contains(enemyName(id), StringComparison.OrdinalIgnoreCase))).ToList();
            var named = !byName.Contains(-1) && byName.Distinct().Count() == byName.Count;
            var slain = enemies.Where((_, i) => kills[named ? byName[i] : i] is var k && (k.Done || k.Have >= k.Need)).ToHashSet();
            result[zone.Key] = new ZoneProgress(fates[0].Have, slain);
        }
        return result;
    }
}
