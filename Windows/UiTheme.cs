using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FateRunner.Core;

namespace FateRunner.Windows;

/// <summary>FateRunner's look: the colour palette, colours per expansion / FATE kind / phase, colour helpers and the window style.</summary>
public static partial class Ui
{
    public static readonly Vector4 Accent = new(0.55f, 0.78f, 1f, 1f);
    public static readonly Vector4 Good = new(0.36f, 0.85f, 0.42f, 1f);
    public static readonly Vector4 Bad = new(0.95f, 0.36f, 0.36f, 1f);
    public static readonly Vector4 Warn = new(1f, 0.78f, 0.3f, 1f);
    public static readonly Vector4 Muted = new(0.62f, 0.62f, 0.66f, 1f);
    public static readonly Vector4 Track = new(0.17f, 0.19f, 0.23f, 1f);
    public static readonly Vector4 CardBg = new(0.11f, 0.13f, 0.17f, 1f);
    public static readonly Vector4 Border = new(0.17f, 0.20f, 0.25f, 1f);
    public static readonly Vector4 Blue = new(0.44f, 0.71f, 1f, 1f);
    public static readonly Vector4 Fate = new(1f, 0.624f, 0.29f, 1f);
    public static readonly Vector4 Fate2 = new(1f, 0.42f, 0.34f, 1f);
    public static readonly Vector4 Card2 = new(0.125f, 0.141f, 0.172f, 1f);
    public static readonly Vector4 TextBright = new(0.925f, 0.933f, 0.95f, 1f);
    public static readonly Vector4 Dim = new(0.42f, 0.44f, 0.48f, 1f);
    public static readonly Vector4 HeroBg = new(0.135f, 0.11f, 0.095f, 1f);
    public static readonly Vector4 HeroEdge = new(0.23f, 0.165f, 0.115f, 1f);

    private static uint U32(Vector4 c) => ImGui.GetColorU32(c);
    private static Vector4 Alpha(Vector4 c, float a) => new(c.X, c.Y, c.Z, a);
    private static Vector4 Lerp(Vector4 a, Vector4 b, float t) => a + (b - a) * t;

    public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);

    public static Vector4 StateColor(bool failed, bool done, bool running)
        => failed ? Bad : done ? Good : running ? Warn : Muted;

    /// <summary>Each expansion's colour (zone tiles and headers).</summary>
    public static Vector4 ExpansionColor(string expansion) => expansion switch
    {
        "A Realm Reborn" => new Vector4(0.45f, 0.72f, 1f, 1f),
        "Heavensward" => new Vector4(0.55f, 0.66f, 0.9f, 1f),
        "Stormblood" => new Vector4(0.95f, 0.42f, 0.45f, 1f),
        "Shadowbringers" => new Vector4(0.61f, 0.48f, 1f, 1f),
        "Endwalker" => new Vector4(0.235f, 0.81f, 0.77f, 1f),
        "Dawntrail" => new Vector4(1f, 0.81f, 0.35f, 1f),
        _ => Fate,
    };

    public static Vector4 KindColor(FateKind k) => k switch
    {
        FateKind.Kill => Bad,
        FateKind.Boss => Fate,
        FateKind.HandIn => Blue,
        FateKind.Escort => new Vector4(0.235f, 0.81f, 0.77f, 1f),
        FateKind.Defend => new Vector4(0.61f, 0.48f, 1f, 1f),
        _ => Muted,
    };

    public static FontAwesomeIcon KindIcon(FateKind k) => k switch
    {
        FateKind.Kill => FontAwesomeIcon.Crosshairs,
        FateKind.Boss => FontAwesomeIcon.Skull,
        FateKind.HandIn => FontAwesomeIcon.HandHolding,
        FateKind.Escort => FontAwesomeIcon.Walking,
        FateKind.Defend => FontAwesomeIcon.ShieldAlt,
        _ => FontAwesomeIcon.Star,
    };

    /// <summary>Friendly name and colour for the engine phase.</summary>
    public static (string Text, Vector4 Color) PhaseLabel(RunPhase phase, bool running) => phase switch
    {
        RunPhase.ToZone => ("Heading to zone", Blue),
        RunPhase.Choosing => ("Choosing a FATE", Warn),
        RunPhase.Travel => ("Travelling", Blue),
        RunPhase.StartNpc => ("Starting FATE", Warn),
        RunPhase.InFate => ("In a FATE", Good),
        RunPhase.AfterFate => ("Wrapping up", Good),
        RunPhase.Dead => ("Knocked out", Bad),
        RunPhase.Done => ("Done", Good),
        RunPhase.Failed => ("Stopped", Bad),
        _ => ("Idle", Muted),
    };

    /// <summary>The FateRunner window look (rounded frames, dark background). Pair with <see cref="PopWindowStyle"/>.</summary>
    public static void PushWindowStyle()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(9, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.086f, 0.094f, 0.114f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.15f, 0.21f, 0.31f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.2f, 0.29f, 0.42f, 1f));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.14f, 0.16f, 0.2f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(0.12f, 0.16f, 0.24f, 1f));
    }

    public static void PopWindowStyle()
    {
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(4);
    }
}
