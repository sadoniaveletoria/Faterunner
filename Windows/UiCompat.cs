using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace FateRunner.Windows;

/// <summary>
/// Public widgets FateRunner no longer draws itself. They stay part of <see cref="Ui"/>
/// so the type's public surface is unchanged.
/// </summary>
public static partial class Ui
{
    /// <summary>
    /// Plugin status: green dot when it's loaded, red when it isn't. Hover for what FateRunner uses it for.
    /// </summary>
    public static void PluginStatus(string name, bool loaded, bool required, string usedFor)
    {
        ImGui.BeginGroup();
        Dot(loaded ? Good : Bad);
        ImGui.SameLine(0, 4);
        if (loaded) ImGui.TextUnformatted(name);
        else ImGui.TextColored(required ? Bad : Muted, name);
        ImGui.EndGroup();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{name}: {(loaded ? "detected" : "not detected")}{(required ? " (required)" : " (optional)")}\n{usedFor}");
    }

    /// <summary>A button tinted with a colour (green Start, red Stop…).</summary>
    public static bool ColorButton(string label, Vector4 color, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(color.X * 0.55f, color.Y * 0.55f, color.Z * 0.55f, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(color.X * 0.7f, color.Y * 0.7f, color.Z * 0.7f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(color.X * 0.85f, color.Y * 0.85f, color.Z * 0.85f, 1f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    /// <summary>Two-colour "label value" text, e.g. "Data  254 items".</summary>
    public static void LabelValue(string label, string value, Vector4? valueColor = null)
    {
        ImGui.TextColored(Muted, label);
        ImGui.SameLine();
        if (valueColor is { } c) ImGui.TextColored(c, value);
        else ImGui.TextUnformatted(value);
    }

    public enum StepMark { Pending, Active, Done, Failed }

    /// <summary>Horizontal step track (Farm — Reduce — Buy …) with dots and labels.</summary>
    public static void StepTrack(IReadOnlyList<(string Label, StepMark Mark)> steps)
    {
        if (steps.Count == 0) return;
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, 7);
        var dl = ImGui.GetWindowDrawList();
        var seg = width / steps.Count;
        dl.AddLine(pos, pos + new Vector2(width, 0), U32(Track), 3f);
        for (var i = 0; i < steps.Count; i++)
        {
            var (label, mark) = steps[i];
            var cx = pos.X + seg * i + seg / 2;
            var col = mark switch { StepMark.Done => Good, StepMark.Active => Warn, StepMark.Failed => Bad, _ => Track };
            if (mark is StepMark.Done or StepMark.Active or StepMark.Failed)
                dl.AddLine(new Vector2(pos.X + seg * i, pos.Y), new Vector2(mark == StepMark.Done ? pos.X + seg * (i + 1) : cx, pos.Y), U32(mark == StepMark.Done ? Good : col), 3f);
            if (mark == StepMark.Active) dl.AddCircleFilled(new Vector2(cx, pos.Y), 9f, U32(Alpha(Warn, 0.25f)));
            dl.AddCircleFilled(new Vector2(cx, pos.Y), 5.5f, U32(col));
            dl.AddCircle(new Vector2(cx, pos.Y), 6.5f, U32(new Vector4(0.08f, 0.09f, 0.11f, 1f)), 0, 2f);
            var ts = ImGui.CalcTextSize(label);
            dl.AddText(new Vector2(cx - ts.X / 2, pos.Y + 11), U32(mark == StepMark.Pending ? Muted : new Vector4(0.9f, 0.91f, 0.93f, 1f)), label);
        }
        ImGui.Dummy(new Vector2(width, 14 + ImGui.GetTextLineHeight() + 4));
    }

    /// <summary>Circular progress ring with the percentage inside.</summary>
    public static void Ring(float fraction, float radius = 19f)
    {
        fraction = Clamp01(fraction);
        var pos = ImGui.GetCursorScreenPos();
        var c = pos + new Vector2(radius, radius);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircle(c, radius - 3, U32(Track), 48, 5f);
        if (fraction > 0)
        {
            var start = -MathF.PI / 2;
            dl.PathArcTo(c, radius - 3, start, start + MathF.PI * 2 * fraction, 48);
            dl.PathStroke(U32(fraction >= 1 ? Good : Good), ImDrawFlags.None, 5f);
        }
        var text = $"{(int)(fraction * 100)}%";
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(c - ts / 2, U32(new Vector4(0.92f, 0.93f, 0.95f, 1f)), text);
        ImGui.Dummy(new Vector2(radius * 2, radius * 2));
    }

    /// <summary>Step marker for lists: ✓ done, glowing ring for current, empty ring for pending, red for failed.</summary>
    public static void CheckCircle(StepMark mark)
    {
        var h = ImGui.GetTextLineHeight();
        var r = h * 0.42f;
        var pos = ImGui.GetCursorScreenPos();
        var c = pos + new Vector2(r + 1, h / 2 + 1);
        var dl = ImGui.GetWindowDrawList();
        switch (mark)
        {
            case StepMark.Done:
                dl.AddCircleFilled(c, r, U32(new Vector4(0.18f, 0.49f, 0.27f, 1f)));
                dl.AddLine(c + new Vector2(-r * 0.45f, 0), c + new Vector2(-r * 0.1f, r * 0.38f), U32(new Vector4(1, 1, 1, 1)), 1.8f);
                dl.AddLine(c + new Vector2(-r * 0.1f, r * 0.38f), c + new Vector2(r * 0.5f, -r * 0.35f), U32(new Vector4(1, 1, 1, 1)), 1.8f);
                break;
            case StepMark.Active:
                dl.AddCircleFilled(c, r + 3, U32(Alpha(Warn, 0.2f)));
                dl.AddCircle(c, r - 1, U32(Warn), 0, 2.4f);
                break;
            case StepMark.Failed:
                dl.AddCircleFilled(c, r, U32(Bad));
                dl.AddLine(c - new Vector2(r * 0.4f, r * 0.4f), c + new Vector2(r * 0.4f, r * 0.4f), U32(new Vector4(1, 1, 1, 1)), 1.8f);
                dl.AddLine(c + new Vector2(-r * 0.4f, r * 0.4f), c + new Vector2(r * 0.4f, -r * 0.4f), U32(new Vector4(1, 1, 1, 1)), 1.8f);
                break;
            default:
                dl.AddCircle(c, r - 1, U32(new Vector4(0.25f, 0.27f, 0.31f, 1f)), 0, 2f);
                break;
        }
        ImGui.Dummy(new Vector2(r * 2 + 4, h));
    }

    /// <summary>Panel inner width (for laying out inside a panel).</summary>
    public static float PanelInner(float width) => width - PanelPad.X * 2;

    /// <summary>Section title inside a panel: a numbered badge, the title, and a muted note on the right.</summary>
    public static void StepHeader(int number, string title, string right = "")
    {
        var h = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var r = h * 0.55f;
        var c = pos + new Vector2(r, h / 2);
        dl.AddCircleFilled(c, r, U32(new Vector4(0.15f, 0.21f, 0.31f, 1f)));
        var n = number.ToString();
        var ns = ImGui.CalcTextSize(n);
        dl.AddText(c - ns / 2, U32(Blue), n);
        ImGui.Dummy(new Vector2(r * 2, h));
        ImGui.SameLine(0, 8);
        ImGui.TextColored(new Vector4(0.9f, 0.91f, 0.93f, 1f), title);
        if (right.Length > 0)
        {
            // Measure on the same line as the title, then push the note to the right edge.
            ImGui.SameLine(0, 8);
            var w = ImGui.CalcTextSize(right).X;
            var gap = AvailX() - w;
            if (gap > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + gap);
            ImGui.TextColored(Muted, right);
        }
        ImGui.Dummy(new Vector2(0, 1));
    }

    /// <summary>
    /// An item line: small game icon, name, a right-aligned value (e.g. "4 / 10"), an optional thin progress bar
    /// under the name, and an optional muted note under that.
    /// </summary>
    public static void ItemRow(uint iconId, string name, string right, Vector4? rightColor = null, float? fraction = null, string? note = null)
    {
        var h = ImGui.GetTextLineHeight();
        var width = AvailX();
        var start = ImGui.GetCursorPosX();
        ItemIcon(iconId, h + 4);
        ImGui.SameLine(0, 8);
        ImGui.BeginGroup();
        var nameX = ImGui.GetCursorPosX();
        var rightW = ImGui.CalcTextSize(right).X;
        var nameMax = width - (nameX - start) - rightW - 12;
        var shown = name;
        while (shown.Length > 4 && ImGui.CalcTextSize(shown).X > nameMax) shown = shown[..^2] + "…";
        ImGui.TextUnformatted(shown);
        if (right.Length > 0)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(start + width - rightW);
            ImGui.TextColored(rightColor ?? Muted, right);
        }
        if (fraction is { } f) Bar(f, width - (nameX - start), 3f);
        if (!string.IsNullOrEmpty(note))
        {
            ImGui.PushTextWrapPos(start + width);
            ImGui.TextColored(Muted, note);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndGroup();
    }

    /// <summary>Gradient bar laid out at the cursor.</summary>
    public static void GradientBar(float fraction, float width = -1, float height = 7f, Vector4? a = null, Vector4? b = null)
    {
        if (width < 0) width = AvailX();
        GradientBarAt(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), width, height, fraction, a, b);
        ImGui.Dummy(new Vector2(width, height + 1));
    }
}
