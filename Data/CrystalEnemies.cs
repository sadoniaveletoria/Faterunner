using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FateRunner.Data;

/// <summary>An enemy the Knowledge Crystal asks for: its zone, name id (BNpcName) and where it's usually found.</summary>
public sealed record CrystalEnemy(uint Territory, uint NameId, Vector3[] Spots);

/// <summary>
/// Final Phantasm's "Slay a …" enemies, four per Dawntrail zone. The game's files don't say where open-world enemies
/// are, so the spots are the busiest places in FFXIV Teamcraft's sightings (MIT license, © 2017 Flavien Normand).
/// </summary>
public static class CrystalEnemies
{
    public static readonly CrystalEnemy[] All =
    [
        new(1187, 13089, [new(430, -140, -310)]), // Turali ratel
        new(1187, 13080, [new(60, -130, -320), new(-50, -120, -345), new(-200, -110, -430), new(-150, -110, -310)]), // megamaguey
        new(1187, 13096, [new(210, 50, 30), new(115, 40, 65), new(220, 30, 160), new(190, 40, -60)]), // longjaw
        new(1187, 13099, [new(-45, 40, 599), new(55, 20, 689)]), // Chirwagur engraver
        new(1188, 12931, [new(-235, 20, -644), new(-395, 0, -684), new(-150, 30, -744)]), // uolon
        new(1188, 12941, [new(609, 10, -375), new(704, 10, -345), new(849, 20, -420)]), // ocelot
        new(1188, 12949, [new(739, 120, 679), new(584, 120, 779), new(844, 120, 669)]), // paper wasp
        new(1188, 12943, [new(-510, 130, -10), new(-684, 140, -55), new(-485, 130, 120), new(-624, 140, 80), new(-385, 110, 15)]), // lesser apollyon
        new(1189, 12956, [new(-455, 20, -529), new(-330, 20, -579)]), // vawtsaral br'aax
        new(1189, 12960, [new(300, 10, -240), new(475, 10, -190), new(574, 20, -290), new(360, 10, -115), new(704, 30, -390)]), // t'ohsoq
        new(1189, 12964, [new(-185, -150, 165), new(65, -170, 185), new(-50, -170, 265), new(10, -160, 60), new(-390, -160, 335), new(-80, -160, 55)]), // branchbearer
        new(1189, 12966, [new(-619, -170, 380), new(-514, -160, 330), new(-704, -150, 185), new(-764, -160, 325), new(-584, -160, 265)]), // blue leafkin
        new(1190, 12972, [new(460, 0, 310), new(644, 20, 275), new(490, 10, 539), new(574, 10, 410), new(634, 20, 490)]), // tumbleclaw
        new(1190, 12989, [new(440, -20, -75), new(310, -10, -440), new(574, 0, -5), new(225, -10, -360), new(574, -20, -115), new(260, -10, -250)]), // ceratoraptor
        new(1190, 12991, [new(190, -10, -559), new(80, 0, -460), new(90, 0, -574), new(-55, 30, -589), new(-55, 10, -445), new(165, -10, -415)]), // rroneek
        new(1190, 12973, [new(-195, 20, -185), new(-245, 10, -10), new(-265, 20, -290), new(-340, 0, 330), new(-485, 10, 285)]), // nopalitender
        new(1191, 13116, [new(380, 130, 155), new(360, 100, 335), new(395, 80, 10), new(270, 90, 195)]), // cauahealoa
        new(1191, 13113, [new(654, 120, -485), new(679, 140, -634), new(644, 130, -340)]), // katobleps
        new(1191, 13104, [new(-455, 40, -235), new(-310, 40, -205), new(-415, 50, -370), new(-285, 60, -300)]), // gomphotherium
        new(1191, 13110, [new(-155, 30, 549), new(-280, 0, 594), new(-220, 20, 470), new(-10, 50, 554), new(-355, 0, 544), new(-165, 20, 699)]), // woolback
        new(1192, 13121, [new(614, 10, 704), new(619, 10, 584), new(495, 0, 674)]), // acrocat
        new(1192, 13129, [new(180, 40, -694), new(235, 40, -604), new(280, 40, -719), new(265, 40, -814)]), // matchlock scorpion
        new(1192, 13136, [new(-290, 40, 70), new(-130, 40, -40), new(-190, 40, 140), new(-95, 40, 105), new(-235, 30, -15)]), // everlasting yew
        new(1192, 13124, [new(-579, 0, 709), new(-559, 0, 829)]), // fluid soul
    ];

    private static readonly Dictionary<uint, string> names = new();

    public static CrystalEnemy? Get(uint nameId) => All.FirstOrDefault(e => e.NameId == nameId);

    /// <summary>The enemy's name in the game's language.</summary>
    public static string Name(uint nameId)
    {
        if (names.TryGetValue(nameId, out var n)) return n;
        n = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>().TryGetRow(nameId, out var row) ? row.Singular.ExtractText() : $"enemy {nameId}";
        return names[nameId] = n;
    }
}
