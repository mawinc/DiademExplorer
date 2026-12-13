using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace DiademExplorer.Windows;

/// <summary>
/// "Skyward" theme for the plugin's own windows: deep night-sky blues with a cyan accent and gold for completions.
/// Pushed in a window's PreDraw and popped in PostDraw, so the rest of Dalamud is untouched.
/// </summary>
public static class Theme
{
    // Palette
    public static readonly Vector4 Bg = Rgb(15, 20, 30);
    public static readonly Vector4 Panel = Rgb(21, 28, 41);
    public static readonly Vector4 PanelHi = Rgb(28, 38, 55);
    public static readonly Vector4 Frame = Rgb(33, 44, 63);
    public static readonly Vector4 FrameHi = Rgb(44, 59, 84);
    public static readonly Vector4 Border = Rgb(47, 62, 88);
    public static readonly Vector4 Accent = Rgb(92, 194, 230);
    public static readonly Vector4 AccentDim = Rgb(46, 112, 140);
    public static readonly Vector4 Gold = Rgb(233, 196, 106);
    public static readonly Vector4 Green = Rgb(110, 212, 140);
    public static readonly Vector4 Red = Rgb(234, 104, 104);
    public static readonly Vector4 Amber = Rgb(242, 180, 80);
    public static readonly Vector4 Violet = Rgb(170, 140, 240);
    public static readonly Vector4 Text = Rgb(232, 238, 246);
    public static readonly Vector4 TextDim = Rgb(150, 162, 182);
    public static readonly Vector4 TextFaint = Rgb(98, 110, 130);

    public static Vector4 Rgb(int r, int g, int b, float a = 1f) => new(r / 255f, g / 255f, b / 255f, a);
    public static Vector4 WithAlpha(this Vector4 c, float a) => new(c.X, c.Y, c.Z, a);

    /// <summary>Pushes the theme; dispose the result to pop it.</summary>
    public static IDisposable Push(bool enabled)
    {
        if (!enabled) return new Noop();
        var s = ImGuiHelpers.GlobalScale;
        var stack = new List<IDisposable>
        {
            ImRaii.PushColor(ImGuiCol.WindowBg, Bg.WithAlpha(0.97f)),
            ImRaii.PushColor(ImGuiCol.ChildBg, Panel),
            ImRaii.PushColor(ImGuiCol.PopupBg, Panel.WithAlpha(0.98f)),
            ImRaii.PushColor(ImGuiCol.Border, Border),
            ImRaii.PushColor(ImGuiCol.FrameBg, Frame),
            ImRaii.PushColor(ImGuiCol.FrameBgHovered, FrameHi),
            ImRaii.PushColor(ImGuiCol.FrameBgActive, FrameHi),
            ImRaii.PushColor(ImGuiCol.TitleBg, Bg),
            ImRaii.PushColor(ImGuiCol.TitleBgActive, Rgb(20, 34, 52)),
            ImRaii.PushColor(ImGuiCol.TitleBgCollapsed, Bg),
            ImRaii.PushColor(ImGuiCol.Button, Frame),
            ImRaii.PushColor(ImGuiCol.ButtonHovered, FrameHi),
            ImRaii.PushColor(ImGuiCol.ButtonActive, AccentDim),
            ImRaii.PushColor(ImGuiCol.Header, AccentDim.WithAlpha(0.45f)),
            ImRaii.PushColor(ImGuiCol.HeaderHovered, AccentDim.WithAlpha(0.65f)),
            ImRaii.PushColor(ImGuiCol.HeaderActive, AccentDim),
            ImRaii.PushColor(ImGuiCol.Tab, Frame),
            ImRaii.PushColor(ImGuiCol.TabHovered, FrameHi),
            ImRaii.PushColor(ImGuiCol.TabActive, AccentDim),
            ImRaii.PushColor(ImGuiCol.CheckMark, Accent),
            ImRaii.PushColor(ImGuiCol.SliderGrab, Accent),
            ImRaii.PushColor(ImGuiCol.SliderGrabActive, Accent),
            ImRaii.PushColor(ImGuiCol.PlotHistogram, Accent),
            ImRaii.PushColor(ImGuiCol.Separator, Border),
            ImRaii.PushColor(ImGuiCol.ScrollbarBg, Bg.WithAlpha(0.6f)),
            ImRaii.PushColor(ImGuiCol.ScrollbarGrab, Frame),
            ImRaii.PushColor(ImGuiCol.ScrollbarGrabHovered, FrameHi),
            ImRaii.PushColor(ImGuiCol.TableHeaderBg, PanelHi),
            ImRaii.PushColor(ImGuiCol.TableRowBg, new Vector4(0, 0, 0, 0)),
            ImRaii.PushColor(ImGuiCol.TableRowBgAlt, PanelHi.WithAlpha(0.35f)),
            ImRaii.PushColor(ImGuiCol.TableBorderLight, Border.WithAlpha(0.6f)),
            ImRaii.PushColor(ImGuiCol.Text, Text),
            ImRaii.PushColor(ImGuiCol.TextDisabled, TextFaint),
            ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 10 * s),
            ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8 * s),
            ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 6 * s),
            ImRaii.PushStyle(ImGuiStyleVar.PopupRounding, 8 * s),
            ImRaii.PushStyle(ImGuiStyleVar.GrabRounding, 6 * s),
            ImRaii.PushStyle(ImGuiStyleVar.TabRounding, 6 * s),
            ImRaii.PushStyle(ImGuiStyleVar.ScrollbarRounding, 8 * s),
            ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(9, 5) * s),
            ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6) * s),
            ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, 10) * s),
            ImRaii.PushStyle(ImGuiStyleVar.ChildBorderSize, 1f),
        };
        return new Stack(stack);
    }

    private sealed class Stack(List<IDisposable> items) : IDisposable
    {
        public void Dispose()
        {
            for (var i = items.Count - 1; i >= 0; i--) items[i].Dispose();
        }
    }

    private sealed class Noop : IDisposable
    {
        public void Dispose() { }
    }
}
