using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using DiademExplorer.Data;

namespace DiademExplorer.Windows;

/// <summary>
/// Settings, grouped by what you're deciding: runs, breaks, what to gather, turn-in and looks. The rarely needed
/// options (NPC names, button texts, zone overrides, achievement tools) are under "Advanced".
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly Plugin plugin;
    private readonly Perf perf = new("Settings window");
    private IDisposable? theme;
    private int extraId;
    private string gbrListResult = string.Empty;

    public SettingsWindow(Plugin plugin) : base("Diadem Explorer Settings###DiademExplorerSettings")
    {
        this.plugin = plugin;
        Size = new Vector2(560, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw() => theme = Theme.Push(plugin.Config.UseTheme);

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        perf.Begin();
        try { DrawInner(); }
        finally { perf.Mark("all"); perf.End(); }
    }

    private void DrawInner()
    {
        var c = plugin.Config;
        var changed = false;

        changed |= DrawRuns(c);
        changed |= DrawBreaks(c);
        changed |= DrawGathering(c);
        changed |= DrawTurnIn(c);
        changed |= DrawLooks(c);
        changed |= DrawAdvanced(c);

        if (changed) c.Save();
    }

    // ------------------------------------------------------------ Runs

    private bool DrawRuns(Configuration c)
    {
        var changed = false;
        Ui.Section("Runs", FontAwesomeIcon.Play);

        ImGui.TextColored(Theme.TextDim, "Jobs to use");
        foreach (var job in Jobs.Gatherers)
        {
            var js = c.Jobs[job];
            using var id = ImRaii.PushId((int)job);
            Ui.GameIcon(Jobs.IconOf(job), ImGui.GetFrameHeight(), js.Enabled ? 1f : 0.4f);
            ImGui.SameLine();
            changed |= ImGui.Checkbox(Jobs.GroupOf(job)?.ToString() ?? Jobs.Abbrev[job], ref js.Enabled);
            ImGui.SameLine(170 * Ui.S);
            ImGui.SetNextItemWidth(110 * Ui.S);
            if (ImGui.InputInt("gearset", ref js.GearsetNumber))
            {
                js.GearsetNumber = Math.Clamp(js.GearsetNumber, 0, 100);
                changed = true;
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Gearset number, as in /gearset change N. 0 = the first gearset found for this job.");
            if (job == Jobs.FSH)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(140 * Ui.S);
                changed |= ImGui.InputTextWithHint("##ah", "AutoHook preset", ref js.AutoHookPreset, 64);
            }
        }

        ImGui.SetNextItemWidth(220 * Ui.S);
        if (ImGui.BeginCombo("Job rotation", RotationLabel(c.Rotation)))
        {
            foreach (var m in Enum.GetValues<RotationMode>())
                if (ImGui.Selectable(RotationLabel(m), m == c.Rotation)) { c.Rotation = m; changed = true; }
            ImGui.EndCombo();
        }

        changed |= ImGui.Checkbox("Go again when the instance ends", ref c.ReenterOnInstanceEnd);
        changed |= ImGui.Checkbox("Stop when every targeted gatherer achievement is done", ref c.StopWhenAllTargetsDone);

        ImGui.SetNextItemWidth(220 * Ui.S);
        changed |= ImGui.SliderInt("Stop after runs", ref c.StopAfterRuns, 0, 30, c.StopAfterRuns == 0 ? "never" : "%d runs");
        ImGui.SetNextItemWidth(220 * Ui.S);
        changed |= ImGui.SliderInt("Stop after", ref c.StopAfterMinutes, 0, 600, c.StopAfterMinutes == 0 ? "never" : "%d min");
        ImGui.SetNextItemWidth(220 * Ui.S);
        changed |= ImGui.SliderInt("Stop when free bag slots below", ref c.StopWhenFreeSlotsBelow, 0, 30, "%d slots");
        ImGuiHelpers.ScaledDummy(8);
        return changed;
    }

    private static string RotationLabel(RotationMode m) => m switch
    {
        RotationMode.StayOnCurrentJob => "Stay on current job",
        RotationMode.NextJobWhenDone => "Next job when its targets are done",
        RotationMode.RoundRobinPerRun => "Switch job every run",
        _ => m.ToString(),
    };

    // ------------------------------------------------------------ Breaks

    private bool DrawBreaks(Configuration c)
    {
        var changed = false;
        Ui.Section("Breaks", FontAwesomeIcon.Coffee);
        changed |= ImGui.Checkbox("Take breaks", ref c.BreaksEnabled);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("After gathering for a while: stop, leave the Diadem, turn in, rest, then carry on.");

        using (ImRaii.Disabled(!c.BreaksEnabled))
        {
            ImGui.SetNextItemWidth(220 * Ui.S);
            changed |= ImGui.SliderInt("Gather for", ref c.BreakWorkMinutes, 30, 120, "%d min");
            ImGui.SetNextItemWidth(220 * Ui.S);
            changed |= ImGui.SliderInt("Rest for", ref c.BreakRestMinutes, 15, 30, "%d min");
            changed |= ImGui.Checkbox("Vary the times a little each break", ref c.BreakVary);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Each break uses the times above ±15%, so they aren't identical every time.");
        }
        if (plugin.Runner.NextBreakIn is { } next && next > TimeSpan.Zero)
            ImGui.TextColored(Theme.TextFaint, $"Next break in {Ui.Duration(next)}.");
        else if (plugin.Runner.RestUntil is { } until)
            ImGui.TextColored(Theme.Amber, $"Resting until {until:HH:mm}.");
        ImGuiHelpers.ScaledDummy(8);
        return changed;
    }

    // ------------------------------------------------------------ Gathering

    private bool DrawGathering(Configuration c)
    {
        var changed = false;
        Ui.Section("What to gather", FontAwesomeIcon.Seedling);

        ImGui.SetNextItemWidth(220 * Ui.S);
        if (ImGui.BeginCombo("Focus", c.Focus == FocusMode.BestValue ? "Best value (recommended)" : "Everything"))
        {
            if (ImGui.Selectable("Best value (recommended)", c.Focus == FocusMode.BestValue)) { c.Focus = FocusMode.BestValue; changed = true; }
            if (ImGui.Selectable("Everything", c.Focus == FocusMode.Everything)) { c.Focus = FocusMode.Everything; changed = true; }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Best value: the items worth the most skyward points (Miner/Botanist), artisanal fish for Fisher,\n"
                             + "plus whatever your ticked achievements need (older grades, clouded nodes).");
        changed |= ImGui.Checkbox("Always gather clouded nodes", ref c.IncludeWeatherOnly);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Clouded nodes are added automatically while an \"Unclouded\" or \"Dauntless Treader\" achievement is ticked.");

        changed |= ImGui.Checkbox("Tell GatherBuddy what to gather each run", ref c.ManageGbrTargets);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hands GatherBuddy the current job's items each run (your own lists are switched off for the run\n"
                             + "and back on afterwards). Untick to use your own GatherBuddy lists instead.");
        changed |= ImGui.Checkbox("Switch on GatherBuddy's auto-aethercannon and windmire jumps", ref c.AutoEnableGbrDiademOptions);

        ImGui.TextColored(Theme.TextFaint, "The item list for each job is on the Gathering page of the main window.");
        ImGuiHelpers.ScaledDummy(8);
        return changed;
    }

    // ------------------------------------------------------------ Turn-in

    private bool DrawTurnIn(Configuration c)
    {
        var changed = false;
        Ui.Section("Turn-in", FontAwesomeIcon.BoxOpen);
        changed |= ImGui.Checkbox("Turn in at Flotpassant before each re-entry", ref c.AutoTurnIn);
        changed |= ImGui.Checkbox("Talk to the game directly (no button clicks)", ref c.NativeTurnIn);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Sends Auto-submit, Request Inspection and tab changes straight to the game.\n"
                             + "Falls back to clicking the window's buttons if that ever stops working.");
        ImGuiHelpers.ScaledDummy(8);
        return changed;
    }

    // ------------------------------------------------------------ Looks

    private bool DrawLooks(Configuration c)
    {
        var changed = false;
        Ui.Section("Look", FontAwesomeIcon.Palette);
        changed |= ImGui.Checkbox("Diadem Explorer theme", ref c.UseTheme);
        changed |= ImGui.Checkbox("Show the overlay during runs", ref c.ShowOverlay);
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Lock it in place", ref c.LockOverlay);
        ImGuiHelpers.ScaledDummy(8);
        return changed;
    }

    // ------------------------------------------------------------ Advanced

    private bool DrawAdvanced(Configuration c)
    {
        var changed = false;
        if (!ImGui.CollapsingHeader("Advanced")) return false;

        ImGui.TextColored(Theme.TextDim, "GatherBuddy lists");
        changed |= ImGui.Checkbox("Create the Diadem lists in GatherBuddy if they're missing", ref c.AutoCreateGbrLists);
        ImGui.SetNextItemWidth(140 * Ui.S);
        if (ImGui.InputInt("Target amount per item", ref c.GbrTargetQuantity))
        {
            c.GbrTargetQuantity = Math.Clamp(c.GbrTargetQuantity, 1, 999999);
            changed = true;
        }
        using (ImRaii.Disabled(!Ipc.GatherBuddyReborn.Loaded))
            if (ImGui.Button("Create / refresh lists in GatherBuddy"))
                gbrListResult = Ipc.GbrDiademLists.CreateOrRefresh((uint)c.GbrTargetQuantity);
        if (gbrListResult.Length > 0) ImGui.TextColored(Theme.TextFaint, gbrListResult);
        ImGuiHelpers.ScaledDummy(6);

        ImGui.TextColored(Theme.TextDim, "NPCs and window text (change for non-English clients)");
        ImGui.SetNextItemWidth(200 * Ui.S);
        changed |= ImGui.InputText("Diadem entry NPC", ref c.EntryNpcName, 64);
        ImGui.SetNextItemWidth(200 * Ui.S);
        changed |= ImGui.SliderInt("Entry menu line", ref c.EntryMenuIndex, 0, 5, "line %d");
        ImGui.SetNextItemWidth(200 * Ui.S);
        changed |= ImGui.InputText("Resource Inspector NPC", ref c.InspectorNpcName, 64);
        ImGui.SetNextItemWidth(200 * Ui.S);
        changed |= ImGui.InputText("\"Auto-submit\" button", ref c.AutoSubmitText, 64);
        ImGui.SetNextItemWidth(200 * Ui.S);
        changed |= ImGui.InputText("\"Request Inspection\" button", ref c.RequestInspectionText, 64);
        ImGuiHelpers.ScaledDummy(6);

        ImGui.TextColored(Theme.TextDim, "Zones");
        ImGui.TextColored(Theme.TextFaint, $"Current zone: {Zones.NameOf(Zones.Current)} ({Zones.Current})");
        changed |= ZoneOverride("Diadem", ref c.DiademTerritoryOverride);
        changed |= ZoneOverride("Firmament", ref c.FirmamentTerritoryOverride);
        ImGuiHelpers.ScaledDummy(6);

        ImGui.TextColored(Theme.TextDim, "Achievements");
        ImGui.SetNextItemWidth(120 * Ui.S);
        ImGui.InputInt("##extra", ref extraId);
        ImGui.SameLine();
        if (ImGui.Button("Add achievement by id") && extraId > 0)
        {
            c.ExtraAchievements.Add((uint)extraId);
            changed = true;
            plugin.Catalog.Scan();
        }
        if (ImGui.Button("Rescan game data")) plugin.Catalog.Scan();
        ImGui.SameLine();
        if (ImGui.Button($"Unhide {c.HiddenAchievements.Count} hidden")) { c.HiddenAchievements.Clear(); changed = true; }
        ImGuiHelpers.ScaledDummy(6);

        ImGui.TextColored(Theme.TextDim, "Troubleshooting");
        changed |= ImGui.Checkbox("Echo each step to chat", ref c.EchoStatusToChat);
        if (ImGui.Button("Copy Flotpassant's window layout"))
        {
            var dump = Automation.UiClicker.DumpInspector(c);
            Svc.Log.Info(dump);
            ImGui.SetClipboardText(dump);
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("With his window open. Also written to /xllog.");
        return changed;
    }

    private static bool ZoneOverride(string name, ref uint value)
    {
        var changed = false;
        using var id = ImRaii.PushId(name);
        ImGui.TextColored(Theme.TextFaint, $"{name}: {(value == 0 ? "detected automatically" : $"zone {value}")}");
        ImGui.SameLine();
        if (ImGui.SmallButton("Use current zone")) { value = Zones.Current; changed = true; }
        ImGui.SameLine();
        if (ImGui.SmallButton("Auto")) { value = 0; changed = true; }
        return changed;
    }
}
