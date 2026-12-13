using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using DiademExplorer.Data;
using Dalamud.Interface.Windowing;

namespace DiademExplorer.Windows;

public sealed class SettingsWindow : Window
{
    private readonly Plugin plugin;
    private int extraId;
    private string gbrListResult = string.Empty;

    public SettingsWindow(Plugin plugin) : base("Diadem Explorer Settings###DiademExplorerSettings")
    {
        this.plugin = plugin;
        Size = new Vector2(520, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private IDisposable? theme;

    public override void PreDraw() => theme = Theme.Push(plugin.Config.UseTheme);

    public override void PostDraw()
    {
        theme?.Dispose();
        theme = null;
    }

    private readonly Perf perf = new("Settings window");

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

        if (ImGui.CollapsingHeader("Run", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Re-enter the Diadem when the instance ends", ref c.ReenterOnInstanceEnd);
            changed |= ImGui.Checkbox("Stop when every targeted gatherer achievement is done", ref c.StopWhenAllTargetsDone);
            ImGui.SetNextItemWidth(120);
            changed |= ImGui.InputInt("Stop after runs (0 = never)", ref c.StopAfterRuns);
            ImGui.SetNextItemWidth(120);
            changed |= ImGui.InputInt("Stop after minutes (0 = never)", ref c.StopAfterMinutes);
            ImGui.SetNextItemWidth(120);
            changed |= ImGui.InputInt("Stop when free bag slots fall below", ref c.StopWhenFreeSlotsBelow);
            changed |= ImGui.Checkbox("Echo status changes to chat", ref c.EchoStatusToChat);
        }

        if (ImGui.CollapsingHeader("Jobs", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var job in Jobs.Gatherers)
            {
                var s = c.Jobs[job];
                ImGui.PushID((int)job);
                changed |= ImGui.Checkbox(Jobs.Abbrev[job], ref s.Enabled);
                ImGui.SameLine(80);
                ImGui.SetNextItemWidth(100);
                changed |= ImGui.InputInt("Gearset # (0 = auto)", ref s.GearsetNumber);
                if (job == Jobs.FSH)
                {
                    ImGui.SetNextItemWidth(200);
                    changed |= ImGui.InputText("AutoHook preset", ref s.AutoHookPreset, 64);
                }
                ImGui.PopID();
            }
            ImGui.TextWrapped("Set the Diadem items for each job in GatherBuddy Reborn's auto-gather list. This plugin turns auto-gather on and off, swaps jobs and keeps the runs going.");
        }

        if (ImGui.CollapsingHeader("GatherBuddy", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Tell GatherBuddy what to gather each run", ref c.ManageGbrTargets);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Each run, hands GatherBuddy the current job's Diadem materials. It switches your own lists off\n"
                                 + "for the run and turns them back on afterwards. Untick to use your own GatherBuddy lists instead.");
            changed |= ImGui.Checkbox("Create the Diadem lists in GatherBuddy if they're missing", ref c.AutoCreateGbrLists);
            changed |= ImGui.Checkbox("Switch on GatherBuddy's Diadem auto-aethercannon and windmire jumps when starting", ref c.AutoEnableGbrDiademOptions);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Turns these two GatherBuddy options on if they're off (auger shots count for \"Force of Nature\";\n"
                                 + "windmires save travel time). If that ever fails, you'll get a message saying where to switch them in GatherBuddy.");
            ImGui.SetNextItemWidth(120);
            if (ImGui.InputInt("Target amount per item", ref c.GbrTargetQuantity))
            {
                c.GbrTargetQuantity = Math.Clamp(c.GbrTargetQuantity, 1, 999999);
                changed = true;
            }

            ImGui.Spacing();
            ImGui.Text("What to gather");
            ImGui.SetNextItemWidth(200);
            if (ImGui.BeginCombo("##focus", c.Focus == FocusMode.BestValue ? "Best value (recommended)" : "Everything"))
            {
                if (ImGui.Selectable("Best value (recommended)", c.Focus == FocusMode.BestValue)) { c.Focus = FocusMode.BestValue; changed = true; }
                if (ImGui.Selectable("Everything", c.Focus == FocusMode.Everything)) { c.Focus = FocusMode.Everything; changed = true; }
                ImGui.EndCombo();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Best value: Miner/Botanist go for the items worth the most ranking points per turn-in\n"
                                 + "(13 per batch, from normal nodes). Fisher goes for artisanal fish, which \"An Ode to Angling\"\n"
                                 + "counts and which pay the most, plus the best regular fish.\n"
                                 + "Every Diadem material should count the same toward the Miner/Botanist achievements.");
            changed |= ImGui.Checkbox("Always gather clouded (umbral-weather) nodes", ref c.IncludeWeatherOnly);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Clouded nodes are added automatically while an \"Unclouded\" or \"Dauntless Treader\" achievement is ticked.\n"
                                 + "Tick this to always include them. GatherBuddy handles them its own way, including its\n"
                                 + "\"Re-enter the Diadem to reset clouded nodes\" option.");

            foreach (var g in Ipc.GbrDiademLists.Groups)
            {
                var job = Jobs.JobOf(g) ?? 0;
                ImGui.TextColored(new Vector4(0.6f, 0.6f, 0.62f, 1),
                    $"  {g} (Lv {GatherFocus.LevelOf(job)}): {GatherFocus.Describe(g, c, plugin.Catalog)}");
                if (ImGui.IsItemHovered())
                {
                    using var tt = ImRaii.Tooltip();
                    foreach (var e in GatherFocus.Select(g, c, plugin.Catalog))
                        ImGui.TextUnformatted($"{e.RawName}  ·  {e.Points} pts / {e.Scrips} scrips per {e.Batch}  ·  {GatherFocus.Reason(e, g, plugin.Catalog)}");
                }
            }
            ImGui.Spacing();

            using (ImRaii.Disabled(!Ipc.GatherBuddyReborn.Loaded))
                if (ImGui.Button("Create / refresh lists in GatherBuddy"))
                    gbrListResult = Ipc.GbrDiademLists.CreateOrRefresh((uint)c.GbrTargetQuantity);
            ImGui.SameLine();
            ImGui.TextDisabled("(?)");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", Ipc.GbrDiademLists.Groups.Select(g =>
                    $"{Ipc.GbrDiademLists.ListName(g)}: {Ipc.GbrDiademLists.ItemsFor(g, 1).Count} Diadem materials")));
            if (gbrListResult.Length > 0) ImGui.TextWrapped(gbrListResult);
        }

        if (ImGui.CollapsingHeader("Turn-in", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Turn in Diadem materials at the Firmament before each re-entry", ref c.AutoTurnIn);
            changed |= ImGui.Checkbox("Talk to the game directly (no button clicks)", ref c.NativeTurnIn);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Sends Auto-submit, Request Inspection and tab changes straight to the game's inspection agent.\n"
                                 + "Falls back to clicking the window's buttons if that ever stops working.");
            ImGui.SetNextItemWidth(200);
            changed |= ImGui.InputText("Resource Inspector name", ref c.InspectorNpcName, 64);
            ImGui.SetNextItemWidth(200);
            changed |= ImGui.InputText("\"Auto-submit\" button text", ref c.AutoSubmitText, 64);
            ImGui.SetNextItemWidth(200);
            changed |= ImGui.InputText("\"Request Inspection\" button text", ref c.RequestInspectionText, 64);
            ImGui.TextWrapped($"The inspector accepts {Inspection.Entries.Count} kinds of Grade 4 materials. Every turn-in is checked against your bags; anything that doesn't go through is skipped and the window layout is written to /xllog.");
            if (ImGui.Button("Log the inspection window layout"))
            {
                var dump = Automation.UiClicker.DumpInspector(c);
                Svc.Log.Info(dump);
                ImGui.SetClipboardText(dump);
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Open Flotpassant's window first. Also copies it to the clipboard.");
        }

        if (ImGui.CollapsingHeader("Entry"))
        {
            ImGui.SetNextItemWidth(200);
            changed |= ImGui.InputText("Entry NPC name", ref c.EntryNpcName, 64);
            ImGui.SetNextItemWidth(120);
            changed |= ImGui.InputInt("Menu line to pick (0 = first)", ref c.EntryMenuIndex);

            ImGui.Text($"Current zone: {Zones.NameOf(Zones.Current)} ({Zones.Current})");
            ImGui.Text($"Diadem override: {(c.DiademTerritoryOverride == 0 ? "auto" : c.DiademTerritoryOverride)}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Use current zone##d")) { c.DiademTerritoryOverride = Zones.Current; changed = true; }
            ImGui.SameLine();
            if (ImGui.SmallButton("Auto##d")) { c.DiademTerritoryOverride = 0; changed = true; }
            ImGui.Text($"Firmament override: {(c.FirmamentTerritoryOverride == 0 ? "auto" : c.FirmamentTerritoryOverride)}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Use current zone##f")) { c.FirmamentTerritoryOverride = Zones.Current; changed = true; }
            ImGui.SameLine();
            if (ImGui.SmallButton("Auto##f")) { c.FirmamentTerritoryOverride = 0; changed = true; }
        }

        if (ImGui.CollapsingHeader("Achievements"))
        {
            ImGui.TextWrapped("Achievements are found by searching the game data for Diadem / Skybuilders' / Firmament wording (English client). Add any that were missed by id.");
            ImGui.SetNextItemWidth(120);
            ImGui.InputInt("Achievement id", ref extraId);
            ImGui.SameLine();
            if (ImGui.Button("Add") && extraId > 0)
            {
                c.ExtraAchievements.Add((uint)extraId);
                changed = true;
                plugin.Catalog.Scan();
            }
            if (ImGui.Button("Rescan game data")) plugin.Catalog.Scan();
            ImGui.SameLine();
            if (ImGui.Button($"Unhide {c.HiddenAchievements.Count} hidden")) { c.HiddenAchievements.Clear(); changed = true; }
        }

        if (ImGui.CollapsingHeader("Overlay"))
        {
            changed |= ImGui.Checkbox("Use the Diadem Explorer theme", ref c.UseTheme);
            changed |= ImGui.Checkbox("Show overlay while running", ref c.ShowOverlay);
            changed |= ImGui.Checkbox("Lock overlay", ref c.LockOverlay);
        }

        if (changed) c.Save();
    }
}
