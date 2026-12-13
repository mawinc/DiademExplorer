using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using DiademExplorer.Data;

namespace DiademExplorer.Windows;

/// <summary>Small always-on-top status card shown while a run is going.</summary>
public sealed class OverlayWindow : Window
{
    private readonly Plugin plugin;
    private IDisposable? theme;

    public OverlayWindow(Plugin plugin)
        : base("Diadem Explorer Overlay###DiademExplorerOverlay",
               ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions() => plugin.Config.ShowOverlay && plugin.Runner.Running;

    public override void PreDraw()
    {
        Flags = plugin.Config.LockOverlay
            ? Flags | ImGuiWindowFlags.NoMove
            : Flags & ~ImGuiWindowFlags.NoMove;
        BgAlpha = 0.85f;
        theme = Theme.Push(plugin.Config.UseTheme);
    }

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        var r = plugin.Runner;
        var s = Ui.S;

        Ui.Pill("RUNNING", Theme.Green);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, r.Status);
        if (r.GbrStatus.Length > 0) ImGui.TextColored(Theme.TextFaint, $"GatherBuddy: {r.GbrStatus}");

        // Time · weather · auger
        var left = r.InstanceTimeLeft is { } t && t > TimeSpan.Zero ? Ui.Duration(t) : "—";
        Ui.FaIcon(FontAwesomeIcon.HourglassHalf, Theme.Accent);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, left);

        var (wName, wIcon) = GameState.Weather;
        if (wIcon != 0)
        {
            ImGui.SameLine(0, 12 * s);
            Ui.GameIcon(wIcon, ImGui.GetTextLineHeight());
            ImGui.SameLine();
            ImGui.TextColored(GameState.IsUmbralWeather ? Theme.Violet : Theme.TextDim, wName);
        }
        if (GameState.AugerCharges is { } a)
        {
            ImGui.SameLine(0, 12 * s);
            Ui.GameIcon(GameState.AugerIcon, ImGui.GetTextLineHeight());
            ImGui.SameLine();
            ImGui.TextColored(a.Current >= a.Max && a.Max > 0 ? Theme.Amber : Theme.TextDim, $"{a.Current}/{a.Max}");
        }

        ImGui.TextColored(Theme.TextDim,
            $"Run {r.RunsThisSession}  ·  {r.BatchesTurnedIn} inspections  ·  Scrips +{r.ScripsGained:N0}  ·  Targets left {plugin.Catalog.RemainingTotal}");

        if (ImGui.SmallButton("Stop")) r.Stop();
        ImGui.SameLine();
        if (ImGui.SmallButton("Open")) plugin.MainWindow.IsOpen = true;
    }
}
