using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace FateRunner.Windows;

/// <summary>Generic widgets shared by FateRunner's windows: dots, sections, pills, chips, toggles, bars, panels, tabs, stat boxes, buttons.</summary>
public static partial class Ui
{
    /// <summary>A filled dot, vertically centred on the current text line.</summary>
    public static void Dot(Vector4 color, float radius = 4.5f)
    {
        var h = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var center = new Vector2(pos.X + radius + 1, pos.Y + h / 2f + 1);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircleFilled(center, radius, ImGui.GetColorU32(color));
        dl.AddCircle(center, radius, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.45f)));
        ImGui.Dummy(new Vector2(radius * 2 + 2, h));
    }

    /// <summary>Coloured section title with a thin rule under it.</summary>
    public static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(Accent, title);
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.GetWindowDrawList().AddLine(pos, pos + new Vector2(w, 0), ImGui.GetColorU32(new Vector4(Accent.X, Accent.Y, Accent.Z, 0.35f)));
        ImGui.Dummy(new Vector2(0, 3));
    }

    /// <summary>A rounded coloured label, e.g. a state ("Farming", "Failed").</summary>
    public static void Pill(string text, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(7, 1);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size + pad * 2, ImGui.GetColorU32(new Vector4(color.X, color.Y, color.Z, 0.22f)), 8f);
        dl.AddRect(pos, pos + size + pad * 2, ImGui.GetColorU32(new Vector4(color.X, color.Y, color.Z, 0.7f)), 8f);
        ImGui.SetCursorScreenPos(pos + pad);
        ImGui.TextColored(color, text);
        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y));
        ImGui.Dummy(size + pad * 2);
    }

    /// <summary>"(?)" that shows a tooltip — keeps long explanations out of the way.</summary>
    public static void Help(string text)
    {
        ImGui.SameLine();
        ImGui.TextColored(Muted, "(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30f);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    /// <summary>A bordered, rounded panel. Use with <c>using (Ui.Card("id", height)) { … }</c>.</summary>
    public static CardScope Card(string id, float height) => new(id, height);

    public readonly struct CardScope : IDisposable
    {
        public CardScope(string id, float height)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 6));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(1f, 1f, 1f, 0.035f));
            ImGui.BeginChild(id, new Vector2(-1, height), true);
        }

        public void Dispose()
        {
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(2);
        }
    }

    /// <summary>A rounded chip with a status dot, e.g. a plugin. Hover text explains it.</summary>
    public static void Chip(string text, bool ok, string tooltip)
    {
        var color = ok ? Good : Bad;
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(8, 2);
        var dotSpace = 13f;
        var full = new Vector2(size.X + pad.X * 2 + dotSpace, size.Y + pad.Y * 2);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + full, U32(ok ? new Vector4(0.13f, 0.15f, 0.18f, 1f) : new Vector4(0.17f, 0.11f, 0.13f, 1f)), full.Y / 2);
        dl.AddRect(pos, pos + full, U32(ok ? new Vector4(0.2f, 0.23f, 0.28f, 1f) : Alpha(Bad, 0.45f)), full.Y / 2);
        var c = pos + new Vector2(pad.X + 4, full.Y / 2);
        dl.AddCircleFilled(c, 6f, U32(Alpha(color, 0.25f)));
        dl.AddCircleFilled(c, 3.6f, U32(color));
        dl.AddText(pos + new Vector2(pad.X + dotSpace, pad.Y), U32(ok ? new Vector4(0.9f, 0.91f, 0.93f, 1f) : new Vector4(0.75f, 0.68f, 0.7f, 1f)), text);
        ImGui.Dummy(full);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    /// <summary>Width a <see cref="Chip"/> will take (to right-align a row of them).</summary>
    public static float ChipWidth(string text) => ImGui.CalcTextSize(text).X + 16 + 13;

    /// <summary>An on/off switch. Returns true when clicked (value already flipped).</summary>
    public static bool Toggle(string label, ref bool value, string? help = null)
    {
        var h = ImGui.GetTextLineHeight();
        var size = new Vector2(h * 1.9f, h * 1.05f);
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetTextLineHeightWithSpacing() - size.Y) / 2 - 1);
        ImGui.PushID(label);
        var clicked = ImGui.InvisibleButton("##tg", new Vector2(size.X, ImGui.GetTextLineHeightWithSpacing()));
        ImGui.PopID();
        if (clicked) value = !value;
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var r = size.Y / 2;
        var bg = value ? new Vector4(0.18f, 0.49f, 0.27f, 1f) : new Vector4(0.23f, 0.25f, 0.29f, 1f);
        if (hovered) bg = new Vector4(bg.X * 1.15f, bg.Y * 1.15f, bg.Z * 1.15f, 1f);
        dl.AddRectFilled(pos, pos + size, U32(bg), r);
        var knob = new Vector2(value ? pos.X + size.X - r : pos.X + r, pos.Y + r);
        dl.AddCircleFilled(knob, r - 2.5f, U32(value ? new Vector4(1, 1, 1, 1) : new Vector4(0.8f, 0.82f, 0.86f, 1f)));
        ImGui.SameLine(0, 8);
        ImGui.TextUnformatted(label);
        if (ImGui.IsItemClicked()) { value = !value; clicked = true; }
        if (help != null) Help(help);
        return clicked;
    }

    /// <summary>Thin rounded progress bar; green when full.</summary>
    public static void Bar(float fraction, float width = -1, float height = 5f, Vector4? color = null)
    {
        fraction = Clamp01(fraction);
        if (width < 0) width = AvailX();
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(width, height), U32(Track), height / 2);
        if (fraction > 0)
            dl.AddRectFilled(pos, pos + new Vector2(Math.Max(height, width * fraction), height),
                             U32(color ?? (fraction >= 1f ? Good : Blue)), height / 2);
        ImGui.Dummy(new Vector2(width, height + 2));
    }

    /// <summary>The game's icon for an item (a grey square while it loads).</summary>
    public static void ItemIcon(uint iconId, float size)
    {
        if (iconId != 0)
        {
            try
            {
                var wrap = Plugin.Textures.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
                ImGui.Image(wrap.Handle, new Vector2(size, size));
                return;
            }
            catch { /* fall through to the placeholder */ }
        }
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(pos, pos + new Vector2(size, size), U32(Track), 4f);
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>The FateRunner "F" logo tile (FATE orange).</summary>
    public static void Logo(float size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilledMultiColor(pos, pos + new Vector2(size, size),
            U32(new Vector4(1f, 0.72f, 0.3f, 1f)), U32(new Vector4(1f, 0.45f, 0.35f, 1f)),
            U32(new Vector4(1f, 0.45f, 0.35f, 1f)), U32(new Vector4(1f, 0.72f, 0.3f, 1f)));
        var ts = ImGui.CalcTextSize("F");
        dl.AddText(pos + new Vector2(size, size) / 2 - ts / 2, U32(new Vector4(0.13f, 0.07f, 0.05f, 1f)), "F");
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>A rounded card with a coloured title, for settings groups.</summary>
    public static void CardTitle(string title)
    {
        ImGui.TextColored(new Vector4(0.55f, 0.77f, 1f, 1f), title);
        ImGui.Dummy(new Vector2(0, 2));
    }

    private static readonly Stack<(Vector2 Start, float Width, Vector4 Bg, Vector4 Edge)> panels = new();
    private static readonly Vector2 PanelPad = new(11, 9);

    /// <summary>
    /// Start of a rounded panel that grows to fit what's drawn inside (drawn behind the content afterwards, so no
    /// fixed height). <paramref name="width"/> 0 = full width. Always pair with <see cref="EndPanel"/>.
    /// </summary>
    public static void BeginPanel(float width = 0, Vector4? bg = null, Vector4? edge = null)
    {
        if (width <= 0) width = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        panels.Push((start, width, bg ?? CardBg, edge ?? Border));
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + PanelPad);
        ImGui.BeginGroup();
    }

    /// <summary>
    /// Width from the cursor to the right edge of where content may go: the inside of the current panel, or the
    /// window's content area outside panels. Use this (not GetContentRegionAvail) to right-align inside panels.
    /// </summary>
    public static float AvailX()
    {
        var x = ImGui.GetCursorScreenPos().X;
        if (panels.Count > 0)
        {
            var (start, width, _, _) = panels.Peek();
            return Math.Max(0, start.X + width - PanelPad.X - x);
        }
        return ImGui.GetContentRegionAvail().X;
    }

    public static void EndPanel()
    {
        var (start, width, bg, edge) = panels.Pop();
        ImGui.EndGroup();
        var max = ImGui.GetItemRectMax();
        var end = new Vector2(start.X + width, max.Y + PanelPad.Y);
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(start, end, U32(bg), 10f);
        dl.AddRect(start, end, U32(edge), 10f);
        dl.ChannelsMerge();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(end - start);
    }

    /// <summary>A muted line with a coloured lead dot, for notes and warnings.</summary>
    public static void Note(string text, Vector4 color)
    {
        Dot(color, 3f);
        ImGui.SameLine(0, 6);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + AvailX());
        ImGui.TextColored(color, text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>Shortens text with "…" to fit a width.</summary>
    public static string Fit(string text, float maxWidth)
    {
        if (maxWidth <= 0) return "";
        if (ImGui.CalcTextSize(text).X <= maxWidth) return text;
        var s = text;
        while (s.Length > 1 && ImGui.CalcTextSize(s + "…").X > maxWidth) s = s[..^1];
        return s.TrimEnd() + "…";
    }

    public static string Clock(long seconds) => seconds >= 3600 ? $"{seconds / 3600}:{seconds % 3600 / 60:D2}:{seconds % 60:D2}" : $"{seconds / 60}:{seconds % 60:D2}";

    /// <summary>Segmented buttons (one of N), e.g. the run mode. Returns true when the choice changed.</summary>
    public static bool Segmented(string id, IReadOnlyList<string> labels, ref int selected, float width, float height)
    {
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(width, height), U32(CardBg), 9f);
        dl.AddRect(pos, pos + new Vector2(width, height), U32(Border), 9f);
        var n = labels.Count;
        var segW = (width - 6 - 3 * (n - 1)) / n;
        var changed = false;
        for (var i = 0; i < n; i++)
        {
            var p = pos + new Vector2(3 + i * (segW + 3), 3);
            var size = new Vector2(segW, height - 6);
            ImGui.SetCursorScreenPos(p);
            if (ImGui.InvisibleButton($"{id}{i}", size) && selected != i) { selected = i; changed = true; }
            var hovered = ImGui.IsItemHovered();
            var on = selected == i;
            if (on)
            {
                dl.AddRectFilled(p, p + size, U32(new Vector4(0.173f, 0.133f, 0.098f, 1f)), 7f);
                dl.AddRect(p, p + size, U32(new Vector4(0.29f, 0.204f, 0.125f, 1f)), 7f);
            }
            else if (hovered) dl.AddRectFilled(p, p + size, U32(new Vector4(1, 1, 1, 0.04f)), 7f);
            var ts = ImGui.CalcTextSize(labels[i]);
            dl.AddText(p + size / 2 - ts / 2, U32(on ? Fate : hovered ? TextBright : Muted), labels[i]);
        }
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(width, height));
        return changed;
    }

    /// <summary>A row of tabs with an orange underline on the open one, and an optional small count per tab.</summary>
    public static void TabStrip(string id, IReadOnlyList<(string Label, string Count)> tabs, ref int selected)
    {
        var width = AvailX();
        var pos = ImGui.GetCursorScreenPos();
        var h = ImGui.GetTextLineHeight() + 12;
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(pos + new Vector2(0, h), pos + new Vector2(width, h), U32(Border), 1f);
        var x = pos.X;
        for (var i = 0; i < tabs.Count; i++)
        {
            var (label, count) = tabs[i];
            var ls = ImGui.CalcTextSize(label);
            var cs = count.Length > 0 ? ImGui.CalcTextSize(count) : Vector2.Zero;
            var w = ls.X + (count.Length > 0 ? cs.X * 0.9f + 6 : 0) + 22;
            var p = new Vector2(x, pos.Y);
            ImGui.SetCursorScreenPos(p);
            if (ImGui.InvisibleButton($"{id}{i}", new Vector2(w, h))) selected = i;
            var hovered = ImGui.IsItemHovered();
            var on = selected == i;
            dl.AddText(p + new Vector2(11, 6), U32(on ? TextBright : hovered ? new Vector4(0.8f, 0.81f, 0.84f, 1f) : Muted), label);
            if (count.Length > 0)
            {
                ImGui.SetWindowFontScale(0.9f);
                dl.AddText(p + new Vector2(11 + ls.X + 5, 7), U32(Dim), count);
                ImGui.SetWindowFontScale(1f);
            }
            if (on) dl.AddRectFilled(p + new Vector2(4, h - 2), p + new Vector2(w - 4, h + 0.5f), U32(Fate), 1.5f);
            x += w + 2;
        }
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(width, h + 4));
    }

    /// <summary>A small box with a big value and a label under it (the stat strip).</summary>
    public static void StatBox(string value, string label, float width, Vector4? valueColor = null)
    {
        var h = ImGui.GetTextLineHeight();
        var height = h * 2.35f + 12;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(width, height), U32(CardBg), 9f);
        dl.AddRect(pos, pos + new Vector2(width, height), U32(Border), 9f);
        ImGui.SetWindowFontScale(1.22f);
        dl.AddText(pos + new Vector2(10, 6), U32(valueColor ?? TextBright), Fit(value, width - 16));
        var vh = ImGui.GetTextLineHeight();
        ImGui.SetWindowFontScale(0.9f);
        dl.AddText(pos + new Vector2(10, 6 + vh + 1), U32(Muted), Fit(label, width - 16));
        ImGui.SetWindowFontScale(1f);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>A small flat button (All / None).</summary>
    public static bool MiniButton(string label)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.133f, 0.149f, 0.18f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.19f, 0.21f, 0.25f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, Muted);
        var clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar(2);
        return clicked;
    }

    /// <summary>Width of a <see cref="MiniButton"/>.</summary>
    public static float MiniButtonWidth(string label)
    {
        var l = label.Contains("##") ? label[..label.IndexOf("##", StringComparison.Ordinal)] : label;
        return ImGui.CalcTextSize(l).X + 16;
    }

    /// <summary>The big Start / Stop button (gradient fill, soft glow).</summary>
    public static bool BigButton(string id, string label, Vector4 color, Vector2 size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var dl = ImGui.GetWindowDrawList();
        var top = hovered ? Lerp(color, new Vector4(1, 1, 1, 1), 0.12f) : color;
        var bottom = Lerp(color, new Vector4(0, 0, 0, 1), held ? 0.4f : 0.28f);
        dl.AddRectFilled(pos + new Vector2(0, 3), pos + size + new Vector2(0, 3), U32(new Vector4(color.X, color.Y, color.Z, 0.18f)), 10f);
        dl.AddRectFilled(pos, pos + size, U32(bottom), 10f);
        dl.AddRectFilledMultiColor(pos + new Vector2(0, 6), pos + size - new Vector2(0, 6), U32(top), U32(top), U32(bottom), U32(bottom));
        dl.AddRectFilled(pos, pos + new Vector2(size.X, 10), U32(top), 10f, ImDrawFlags.RoundCornersTop);
        ImGui.SetWindowFontScale(1.12f);
        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + size / 2 - ts / 2, U32(new Vector4(1, 1, 1, 1)), label);
        ImGui.SetWindowFontScale(1f);
        return clicked;
    }
}
