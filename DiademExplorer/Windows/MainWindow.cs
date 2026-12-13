using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using DiademExplorer.Automation;
using DiademExplorer.Data;
using DiademExplorer.Ipc;

namespace DiademExplorer.Windows;

/// <summary>
/// Main window: a sidebar with four pages — Dashboard (live run + game state), Achievements, Gathering (what
/// GatherBuddy is told to gather and why) and Turn-in (Flotpassant).
/// </summary>
public sealed class MainWindow : Window
{
    private enum Page { Dashboard, Achievements, Gathering, TurnIn, Requirements }

    private static readonly uint[] SkywardThresholds = { 50_000, 150_000, 500_000 };

    private readonly Plugin plugin;
    private Page page = Page.Dashboard;
    private string search = string.Empty;
    private IDisposable? theme;
    private readonly Perf perf = new("Main window");

    public MainWindow(Plugin plugin) : base("Diadem Explorer###DiademExplorerMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(820, 600), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(1040, 760);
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
        finally { perf.End(); }
    }

    private void DrawInner()
    {
        var s = Ui.S;
        using (var side = ImRaii.Child("##sidebar", new Vector2(190 * s, 0), true))
            if (side) DrawSidebar();
        perf.Mark("sidebar");

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0)))
        using (var content = ImRaii.Child("##content", Vector2.Zero, false))
        {
            if (!content) return;
            switch (page)
            {
                case Page.Dashboard: DrawDashboard(); break;
                case Page.Achievements: DrawAchievements(); break;
                case Page.Gathering: DrawGathering(); break;
                case Page.TurnIn: DrawTurnIn(); break;
                case Page.Requirements: DrawRequirements(); break;
            }
            perf.Mark($"page {page}");
        }
    }

    // ===================================================== Sidebar

    private void DrawSidebar()
    {
        var s = Ui.S;
        var r = plugin.Runner;

        ImGui.TextColored(Theme.Accent, "DIADEM");
        ImGui.SameLine(0, 4 * s);
        ImGui.TextColored(Theme.Text, "EXPLORER");
        var resting = r.State == RunState.Resting;
        Ui.Pill(resting ? "RESTING" : r.Running ? "RUNNING" : "IDLE", resting ? Theme.Amber : r.Running ? Theme.Green : Theme.TextFaint);
        ImGuiHelpers.ScaledDummy(6);

        var targetsLeft = plugin.Catalog.RemainingTotal;
        var batches = Inspection.Pending().Sum(p => p.Batches);
        NavItem(Page.Dashboard, FontAwesomeIcon.Home, "Dashboard", "");
        NavItem(Page.Achievements, FontAwesomeIcon.Trophy, "Achievements", targetsLeft > 0 ? targetsLeft.ToString() : "");
        NavItem(Page.Gathering, FontAwesomeIcon.Seedling, "Gathering", "");
        NavItem(Page.TurnIn, FontAwesomeIcon.BoxOpen, "Turn-in", batches > 0 ? batches.ToString() : "");
        var problems = RequirementProblems();
        NavItem(Page.Requirements, FontAwesomeIcon.Plug, "Requirements", problems > 0 ? problems.ToString() : "");

        // Bottom: sync + settings
        var bottomH = ImGui.GetFrameHeightWithSpacing() * 2 + 8 * s;
        ImGui.SetCursorPosY(ImGui.GetWindowHeight() - bottomH - ImGui.GetStyle().WindowPadding.Y);
        var sync = plugin.Catalog;
        var syncLabel = sync.Sync switch
        {
            SyncState.LoadingCompletion => "Loading…",
            SyncState.LoadingProgress => $"Syncing {sync.SyncDone}/{sync.SyncTotal}",
            _ => "Sync achievements",
        };
        using (ImRaii.Disabled(sync.Sync != SyncState.Idle))
            if (IconButtonFull(FontAwesomeIcon.Sync, syncLabel)) sync.SyncFromCharacter();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Read completed achievements and progress counters from your character.\n"
                             + (sync.LastSynced is { } ls ? $"Last synced {ls:HH:mm:ss}" : "Not synced yet this session"));
        if (IconButtonFull(FontAwesomeIcon.Cog, "Settings")) plugin.SettingsWindow.Toggle();
    }

    private void NavItem(Page p, FontAwesomeIcon icon, string label, string badge)
    {
        var s = Ui.S;
        var selected = page == p;
        var h = 32 * s;
        var w = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        if (ImGui.InvisibleButton($"##nav{p}", new Vector2(w, h))) page = p;
        var hovered = ImGui.IsItemHovered();
        if (selected || hovered)
            dl.AddRectFilled(pos, pos + new Vector2(w, h),
                ImGui.GetColorU32(selected ? Theme.AccentDim.WithAlpha(0.55f) : Theme.FrameHi.WithAlpha(0.6f)), 6 * s);
        if (selected)
            dl.AddRectFilled(pos, pos + new Vector2(3 * s, h), ImGui.GetColorU32(Theme.Accent), 2 * s);

        var color = selected ? Theme.Text : Theme.TextDim;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconStr = icon.ToIconString();
            var isz = ImGui.CalcTextSize(iconStr);
            dl.AddText(pos + new Vector2(12 * s + (18 * s - isz.X) / 2, (h - isz.Y) / 2),
                       ImGui.GetColorU32(selected ? Theme.Accent : Theme.TextDim), iconStr);
        }
        var tsz = ImGui.CalcTextSize(label);
        dl.AddText(pos + new Vector2(38 * s, (h - tsz.Y) / 2), ImGui.GetColorU32(color), label);

        if (badge.Length > 0)
        {
            var bsz = ImGui.CalcTextSize(badge) + new Vector2(10, 2) * s;
            var bpos = pos + new Vector2(w - bsz.X - 8 * s, (h - bsz.Y) / 2);
            dl.AddRectFilled(bpos, bpos + bsz, ImGui.GetColorU32(Theme.Gold.WithAlpha(0.22f)), bsz.Y / 2);
            dl.AddText(bpos + new Vector2(5, 1) * s, ImGui.GetColorU32(Theme.Gold), badge);
        }
        ImGui.Dummy(new Vector2(0, 2 * s));
    }

    private static bool IconButtonFull(FontAwesomeIcon icon, string label)
    {
        var w = ImGui.GetContentRegionAvail().X;
        using var id = ImRaii.PushId(label);
        var clicked = ImGui.Button("##btn", new Vector2(w, ImGui.GetFrameHeight()));
        var min = ImGui.GetItemRectMin();
        var dl = ImGui.GetWindowDrawList();
        var pad = ImGui.GetStyle().FramePadding;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(min + pad, ImGui.GetColorU32(Theme.Accent), icon.ToIconString());
        dl.AddText(min + pad + new Vector2(24 * Ui.S, 0), ImGui.GetColorU32(Theme.Text), label);
        return clicked;
    }

    // ===================================================== Dashboard

    private void DrawDashboard()
    {
        var s = Ui.S;
        var r = plugin.Runner;
        var cfg = plugin.Config;

        var subtitle = r.Running
            ? r.GbrStatus.Length > 0 ? $"{r.Status}  ·  GatherBuddy: {r.GbrStatus}" : r.Status
            : $"Idle  ·  {Zones.NameOf(Zones.Current)}";
        Ui.Banner(GameState.DiademBannerImage, 118 * s, "The Diadem", subtitle,
                  r.State == RunState.Resting ? Theme.Amber : r.Running ? Theme.Green : Theme.TextDim,
                  r.State == RunState.Resting ? "RESTING" : r.Running ? "RUNNING" : "IDLE");
        perf.Mark("banner");
        ImGuiHelpers.ScaledDummy(4);

        DrawControls();
        perf.Mark("controls");
        ImGuiHelpers.ScaledDummy(4);
        DrawTiles();
        perf.Mark("tiles");
        ImGuiHelpers.ScaledDummy(6);

        Ui.Section("Gatherers", FontAwesomeIcon.UserFriends);
        DrawJobCards();
        perf.Mark("job cards");
        ImGuiHelpers.ScaledDummy(6);

        DrawNowGathering();
        perf.Mark("now gathering");
        ImGuiHelpers.ScaledDummy(6);
        DrawRecentTurnIns();
        perf.Mark("recent turn-ins");

        if (!plugin.Catalog.ClientDataLoaded && plugin.Catalog.Sync == SyncState.Idle)
        {
            ImGuiHelpers.ScaledDummy(6);
            Ui.FaIcon(FontAwesomeIcon.InfoCircle, Theme.Amber);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Amber, "Achievements aren't loaded yet. Press \"Sync achievements\" in the sidebar.");
        }
        _ = cfg;
    }

    private void DrawControls()
    {
        var s = Ui.S;
        var r = plugin.Runner;
        var cfg = plugin.Config;
        var missing = DiademRunner.MissingDependencies();
        var big = new Vector2(130 * s, 38 * s);

        if (!r.Running)
        {
            using var c1 = ImRaii.PushColor(ImGuiCol.Button, Theme.Rgb(38, 120, 76));
            using var c2 = ImRaii.PushColor(ImGuiCol.ButtonHovered, Theme.Rgb(48, 146, 92));
            using var d = ImRaii.Disabled(missing.Length > 0);
            if (ImGui.Button("Start", big)) r.Start();
        }
        else
        {
            using var c1 = ImRaii.PushColor(ImGuiCol.Button, Theme.Rgb(140, 52, 52));
            using var c2 = ImRaii.PushColor(ImGuiCol.ButtonHovered, Theme.Rgb(170, 64, 64));
            if (ImGui.Button("Stop", big)) r.Stop();
        }
        if (missing.Length > 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Install / enable: {string.Join(", ", missing)}");

        ImGui.SameLine();
        var batches = Inspection.Pending().Sum(p => p.Batches);
        using (ImRaii.Disabled(r.Running || batches == 0 || !Zones.InFirmament(cfg)))
            if (ImGui.Button($"Turn in now ({batches})", new Vector2(0, big.Y))) r.TurnInNow();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Zones.InFirmament(cfg) ? $"Walk to {cfg.InspectorNpcName} and turn in every full batch." : "Only in the Firmament.");

        ImGui.SameLine();
        using (ImRaii.Disabled(r.Running || !GameState.CanLeaveDuty || !Zones.InDiadem(cfg)))
            if (ImGui.Button("Leave Diadem", new Vector2(0, big.Y))) GameState.LeaveDuty();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Leaves the duty directly (no menus). Available in the Diadem while nothing is running.");

        // Rotation on the right
        var comboW = 170 * s;
        ImGui.SameLine(ImGui.GetContentRegionMax().X - comboW);
        using (ImRaii.Group())
        {
            ImGui.TextColored(Theme.TextDim, "Job rotation");
            ImGui.SetNextItemWidth(comboW);
            if (ImGui.BeginCombo("##rotation", RotationLabel(cfg.Rotation)))
            {
                foreach (var m in Enum.GetValues<RotationMode>())
                    if (ImGui.Selectable(RotationLabel(m), m == cfg.Rotation)) { cfg.Rotation = m; cfg.Save(); }
                ImGui.EndCombo();
            }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Stay: keep the current job.\nNext when done: move on once a job's targets are complete.\nEvery run: switch job each time you re-enter.");
    }

    private void DrawTiles()
    {
        var s = Ui.S;
        var r = plugin.Runner;
        var cfg = plugin.Config;
        const int count = 5;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var w = (ImGui.GetContentRegionAvail().X - spacing * (count - 1)) / count;
        var h = 58 * s;

        // Instance timer (exact, from the duty director)
        var inDiadem = Zones.InDiadem(cfg);
        var left = r.InstanceTimeLeft;
        Ui.Tile("##t_time", w, h, 0, FontAwesomeIcon.HourglassHalf, Theme.Accent,
                inDiadem && left is { } t && t > TimeSpan.Zero ? Ui.Duration(t) : "Not in the Diadem",
                inDiadem ? "instance time left" : "instance timer",
                "Read from the game's duty timer.");
        ImGui.SameLine();

        // Weather
        var (wName, wIcon) = GameState.Weather;
        var umbral = GameState.IsUmbralWeather;
        Ui.Tile("##t_weather", w, h, wIcon, FontAwesomeIcon.Cloud, umbral ? Theme.Violet : Theme.Accent,
                wName.Length > 0 ? wName : "—",
                umbral ? $"clouded nodes up · {Ui.Duration(WeatherForecast.TimeLeft)} left" : $"{Ui.Duration(WeatherForecast.TimeLeft)} left");
        if (ImGui.IsItemHovered()) Ui.WeatherForecastTooltip(Zones.Current);
        ImGui.SameLine();

        // Scrips
        var scrips = GameState.Scrips;
        Ui.Tile("##t_scrips", w, h, GameState.SkybuildersScripIcon, FontAwesomeIcon.Coins, Theme.Gold,
                scrips.ToString("N0"),
                r.ScripsGained > 0 ? $"+{r.ScripsGained:N0} this session" : "Skybuilders' Scrips",
                cfg.InspectorTotal.Length > 0 ? $"Flotpassant's window total: {cfg.InspectorTotal}" : "");
        ImGui.SameLine();

        // Aetheromatic auger charges (duty action)
        var auger = GameState.AugerCharges;
        Ui.Tile("##t_auger", w, h, GameState.AugerIcon, FontAwesomeIcon.Bolt, Theme.Amber,
                auger is { } a ? $"{a.Current} / {a.Max}" : "Only in the Diadem",
                auger is { } a2 && a2.Current >= a2.Max && a2.Max > 0 ? "auger ready to fire" : "auger charges",
                "Aetheromatic Auger charges, read from the duty action manager.\nFiring it counts for \"Force of Nature\".");
        ImGui.SameLine();

        // Session
        Ui.Tile("##t_session", w, h, 0, FontAwesomeIcon.Stopwatch, Theme.Green,
                r.Running ? $"Run {r.RunsThisSession} · {r.SessionTime:hh\\:mm}" : $"{r.RunsThisSession} runs",
                $"{r.ItemsTurnedIn:N0} items turned in",
                $"{r.BatchesTurnedIn} inspections, {r.ItemsTurnedIn:N0} items turned in this session.");
    }

    private void DrawJobCards()
    {
        var s = Ui.S;
        var cfg = plugin.Config;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var w = (ImGui.GetContentRegionAvail().X - spacing * 2) / 3f;
        var style = ImGui.GetStyle();
        var iconSize = 52 * s;
        var line = ImGui.GetTextLineHeight();
        // Top: icon beside three text lines. Bottom: skyward line + bar. Plus padding and a little slack.
        var top = MathF.Max(iconSize, line * 3 + style.ItemSpacing.Y * 2);
        var h = top + style.ItemSpacing.Y * 2 + 2 * s + line + style.ItemSpacing.Y + 6 * s + style.WindowPadding.Y * 2 + 6 * s;
        var current = GameActions.CurrentJob;

        for (var i = 0; i < Jobs.Gatherers.Length; i++)
        {
            var job = Jobs.Gatherers[i];
            var group = Jobs.GroupOf(job)!.Value;
            var entries = plugin.Catalog.In(group).ToList();
            var done = entries.Count(e => e.Complete);
            var targetsLeft = plugin.Catalog.RemainingFor(group);
            var settings = cfg.Jobs[job];
            var isCurrent = current == job;
            var level = GatherFocus.LevelOf(job);
            var scoreKnown = cfg.SkywardScores.TryGetValue(job, out var score);
            var next = SkywardThresholds.FirstOrDefault(t => score < t);

            if (i > 0) ImGui.SameLine();
            using var border = ImRaii.PushColor(ImGuiCol.Border, isCurrent ? Theme.Accent : Theme.Border);
            using var bw = ImRaii.PushStyle(ImGuiStyleVar.ChildBorderSize, isCurrent ? 2f : 1f);
            using var child = ImRaii.Child($"##card{job}", new Vector2(w, h), true, ImGuiWindowFlags.NoScrollbar);
            if (!child) continue;

            Ui.GameIcon(Jobs.IconOf(job), iconSize, settings.Enabled ? 1f : 0.4f);
            ImGui.SameLine();
            using (ImRaii.Group())
            {
                ImGui.TextColored(settings.Enabled ? Theme.Text : Theme.TextFaint, group.ToString());
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextDim, level > 0 ? $"Lv {level}" : "");
                if (isCurrent)
                {
                    ImGui.SameLine();
                    Ui.Pill("current", Theme.Accent);
                }
                ImGui.TextColored(Theme.TextDim, targetsLeft > 0 ? $"{targetsLeft} target{(targetsLeft == 1 ? "" : "s")} left" : "No targets left");
                ImGui.TextColored(Theme.TextFaint, $"{done}/{entries.Count} achievements");
            }
            ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
            var on = settings.Enabled;
            if (ImGui.Checkbox($"##en{job}", ref on)) { settings.Enabled = on; cfg.Save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use this job in runs");

            ImGuiHelpers.ScaledDummy(2);
            if (scoreKnown)
            {
                ImGui.TextColored(Theme.Gold, $"Skyward {score:N0}");
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextFaint, next > 0 ? $"/ {next:N0}" : "· all tiers done");
            }
            else
                ImGui.TextColored(Theme.TextFaint, "Skyward score: visit Flotpassant");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Skyward score for this class, as shown in Flotpassant's window at the last turn-in.\n"
                                 + "Tiers: 50,000 / 150,000 / 500,000 (Skyward Sledgehammer, Scythe, Rod I–III).");
            if (scoreKnown) Ui.Bar(next > 0 ? (float)score / next : 1f, next > 0 ? Theme.Gold : Theme.Green, 6 * s);
            else ImGui.Dummy(new Vector2(0, 6 * s));
        }
    }

    /// <summary>Icons of what the current (or first enabled) gatherer will be told to gather, with rewards on hover.</summary>
    private void DrawNowGathering()
    {
        var s = Ui.S;
        var cfg = plugin.Config;
        var current = GameActions.CurrentJob;
        var job = Jobs.Gatherers.Contains(current) ? current
            : Jobs.Gatherers.FirstOrDefault(j => cfg.Jobs.TryGetValue(j, out var js) && js.Enabled);
        if (job == 0) return;
        var group = Jobs.GroupOf(job)!.Value;
        var items = GatherFocus.Select(group, cfg, plugin.Catalog)
                               .OrderByDescending(e => e.PointsPerItem).ThenByDescending(e => e.ScripsPerItem).ToList();

        Ui.Section($"{(plugin.Runner.Running ? "Gathering now" : "Next run")}: {group}", FontAwesomeIcon.Seedling);
        if (items.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "Nothing this job can gather right now.");
            return;
        }
        ImGui.TextColored(Theme.TextDim, GatherFocus.Describe(group, cfg, plugin.Catalog));
        var size = 34 * s;
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + ImGui.GetStyle().ItemSpacing.X) / (size + ImGui.GetStyle().ItemSpacing.X)));
        var shown = items.Take(perRow * 2).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            if (i % perRow != 0) ImGui.SameLine();
            var e = shown[i];
            Ui.GameIcon(GameState.ItemIcon(e.RawItemId), size);
            if (ImGui.IsItemHovered())
            {
                using var tt = ImRaii.Tooltip();
                ImGui.TextColored(e.Artisanal ? Theme.Violet : Theme.Text, e.RawName);
                ImGui.TextColored(Theme.Gold, $"{e.Points} skyward pts · {e.Scrips} scrips per {e.Batch}");
                ImGui.TextColored(Theme.TextFaint, GatherFocus.Reason(e, group, plugin.Catalog));
            }
        }
        if (items.Count > shown.Count)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextFaint, $"+{items.Count - shown.Count} more on the Gathering page");
        }
    }

    private void DrawRecentTurnIns()
    {
        var r = plugin.Runner;
        Ui.Section("Recent turn-ins", FontAwesomeIcon.History);
        if (r.History.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "None yet this session. They'll appear here after each visit to Flotpassant.");
            return;
        }
        foreach (var h in r.History.Take(4))
        {
            var job = Jobs.JobOf(h.Group) ?? 0;
            Ui.GameIcon(Jobs.IconOf(job), ImGui.GetTextLineHeight());
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextDim, h.At.ToString("HH:mm"));
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, $"{h.Items} {h.Group} items");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Gold, $"+{h.Scrips} scrips");
        }
    }

    // ===================================================== Requirements

    /// <summary>Things that stop or hurt runs: missing required plugins, GatherBuddy options off, lists missing.</summary>
    private int RequirementProblems()
    {
        var n = 0;
        if (!GatherBuddyReborn.Loaded) n++;
        if (!VNavmesh.Loaded) n++;
        if (GbrSettings.Get(GbrSettings.AetherCannon) == false) n++;
        if (GbrSettings.Get(GbrSettings.WindmireJumps) == false) n++;
        return n;
    }

    private void DrawRequirements()
    {
        var s = Ui.S;

        Ui.Section("Required plugins", FontAwesomeIcon.Plug);
        ReqRow("GatherBuddy Reborn", "Does the gathering. Diadem Explorer tells it what to gather each run.",
               GatherBuddyReborn.Loaded, true);
        ReqRow("vnavmesh", "Walks to Aurvael and Flotpassant in the Firmament.", VNavmesh.Loaded, true);
        ImGuiHelpers.ScaledDummy(8);

        Ui.Section("Optional plugins", FontAwesomeIcon.PuzzlePiece);
        ReqRow("AutoHook", "Fishing for Fisher runs (an AutoHook preset can be set in Settings).", AutoHook.Loaded, false);
        ReqRow("YesAlready", "Not needed: Diadem Explorer answers the entry prompts itself.", IpcSafe.PluginLoaded("YesAlready"), false);
        ImGuiHelpers.ScaledDummy(8);

        Ui.Section("GatherBuddy settings", FontAwesomeIcon.SlidersH);
        var cannon = GbrSettings.Get(GbrSettings.AetherCannon);
        ReqRow(GbrSettings.Label(GbrSettings.AetherCannon),
               "Fires the aetheromatic auger when the gauge is ready. Counts for \"Force of Nature\".",
               cannon, true, cannon == false ? "Turn on" : "", () => TurnOnGbr(GbrSettings.AetherCannon));
        var windmire = GbrSettings.Get(GbrSettings.WindmireJumps);
        ReqRow(GbrSettings.Label(GbrSettings.WindmireJumps),
               "Uses windmires to jump between islands: less travel time.",
               windmire, true, windmire == false ? "Turn on" : "", () => TurnOnGbr(GbrSettings.WindmireJumps));
        ReqRow("Diadem lists", "\"Diadem - Miner / Botanist / Fisher\" auto-gather lists in GatherBuddy.",
               GatherBuddyReborn.Loaded ? GbrDiademLists.AllExist() : null, false,
               GatherBuddyReborn.Loaded && !GbrDiademLists.AllExist() ? "Create" : "",
               () => Svc.Chat.Print($"[Diadem Explorer] {GbrDiademLists.CreateOrRefresh((uint)Math.Max(1, plugin.Config.GbrTargetQuantity))}"));

        var auto = plugin.Config.AutoEnableGbrDiademOptions;
        ImGuiHelpers.ScaledDummy(4);
        if (ImGui.Checkbox("Switch these GatherBuddy options on automatically when starting a run", ref auto))
        {
            plugin.Config.AutoEnableGbrDiademOptions = auto;
            plugin.Config.Save();
        }
        ImGui.TextColored(Theme.TextFaint, $"They're also in {GbrSettings.WhereToFind}.");
        _ = s;
    }

    private static void TurnOnGbr(string option)
    {
        if (!GbrSettings.TurnOn(option))
            Svc.Chat.PrintError($"[Diadem Explorer] Couldn't switch it from here. Turn on \"{GbrSettings.Label(option)}\" in {GbrSettings.WhereToFind}.");
    }

    /// <summary>One requirement: status icon, name, what it's for, and an optional fix button.</summary>
    private static void ReqRow(string name, string description, bool? ok, bool important, string fixLabel = "", Action? fix = null)
    {
        var s = Ui.S;
        var color = ok == true ? Theme.Green : ok == false ? (important ? Theme.Amber : Theme.TextFaint) : Theme.TextFaint;
        var icon = ok == true ? FontAwesomeIcon.CheckCircle
                 : ok == false ? (important ? FontAwesomeIcon.ExclamationCircle : FontAwesomeIcon.Circle)
                 : FontAwesomeIcon.QuestionCircle;

        using var id = ImRaii.PushId(name);
        using (ImRaii.Group())
        {
            Ui.FaIcon(icon, color);
            ImGui.SameLine(0, 8 * s);
            using (ImRaii.Group())
            {
                ImGui.TextColored(ok == true ? Theme.Text : color == Theme.TextFaint ? Theme.TextDim : color, name);
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextFaint, ok == true ? "· on" : ok == false ? (important ? "· needs attention" : "· not installed / off") : "· unknown");
                ImGui.TextColored(Theme.TextDim, description);
            }
        }
        if (fixLabel.Length > 0 && fix != null)
        {
            ImGui.SameLine(ImGui.GetContentRegionMax().X - 90 * s);
            if (ImGui.Button(fixLabel, new Vector2(90 * s, 0))) fix();
        }
        ImGuiHelpers.ScaledDummy(4);
    }

    private static string RotationLabel(RotationMode m) => m switch
    {
        RotationMode.StayOnCurrentJob => "Stay on current job",
        RotationMode.NextJobWhenDone => "Next job when done",
        RotationMode.RoundRobinPerRun => "Switch every run",
        _ => m.ToString(),
    };

    // ===================================================== Achievements

    private void DrawAchievements()
    {
        var s = Ui.S;
        var cfg = plugin.Config;
        var visible = plugin.Catalog.Visible.ToList();
        var done = visible.Count(a => a.Complete);
        var pts = visible.Where(a => a.Complete).Sum(a => a.Points);
        var ptsTotal = visible.Sum(a => a.Points);

        Ui.Section("Achievements", FontAwesomeIcon.Trophy);
        ImGui.TextColored(Theme.Text, $"{done} / {visible.Count} earned");
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextFaint, $"·  {pts} / {ptsTotal} achievement points");
        Ui.Bar(visible.Count == 0 ? 0 : (float)done / visible.Count, Theme.Gold, 8 * s);
        ImGuiHelpers.ScaledDummy(4);

        ImGui.SetNextItemWidth(240 * s);
        ImGui.InputTextWithHint("##search", "Search name or description…", ref search, 64);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(140 * s);
        if (ImGui.BeginCombo("##view", cfg.View == AchievementView.Targeted ? "Farming only" : "All achievements"))
        {
            if (ImGui.Selectable("All achievements", cfg.View == AchievementView.All)) { cfg.View = AchievementView.All; cfg.Save(); }
            if (ImGui.Selectable("Farming only", cfg.View == AchievementView.Targeted)) { cfg.View = AchievementView.Targeted; cfg.Save(); }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Checkbox("Hide completed", ref cfg.HideCompleted)) cfg.Save();

        using var bar = ImRaii.TabBar("##groups");
        if (!bar) return;
        foreach (var g in Enum.GetValues<JobGroup>())
        {
            var all = plugin.Catalog.In(g).ToList();
            using var tab = ImRaii.TabItem($"{g}  {all.Count(e => e.Complete)}/{all.Count}###tab{g}");
            if (!tab) continue;

            ImGui.TextColored(Theme.TextFaint, g switch
            {
                JobGroup.Crafters => "Tracked only: crafting happens in the Firmament, not the Diadem.",
                JobGroup.General => "Skyward score across classes, tool orders, Kupo of Fortune, auger and fêtes.",
                _ => "Gathered Diadem materials count once they're turned in at the Firmament.",
            });
            DrawAchievementTable(g, all.Where(PassesFilter).ToList(), all);
        }
    }

    /// <summary>
    /// Progress for skyward-score achievements from the scores saved at Flotpassant's window, since the server
    /// doesn't send a counter for them. Null when the score isn't known (crafters, or not read yet).
    /// </summary>
    private (uint Current, uint Max)? SkywardProgress(uint achievementId)
    {
        var scores = plugin.Config.SkywardScores;
        uint Tier(uint id, uint first) => SkywardThresholds[Math.Clamp((int)(id - first), 0, 2)];

        // Per gatherer: Skyward Sledgehammer (MIN), Scythe (BTN), Rod (FSH), tiers I-III.
        (uint First, uint Job)[] perClass = { (2513, Jobs.MIN), (2516, Jobs.BTN), (2519, Jobs.FSH) };
        foreach (var (first, job) in perClass)
            if (achievementId >= first && achievementId < first + 3)
                return scores.TryGetValue(job, out var sc) ? (Math.Min(sc, Tier(achievementId, first)), Tier(achievementId, first)) : null;

        var known = Jobs.Gatherers.Where(scores.ContainsKey).Select(j => scores[j]).ToList();
        return achievementId switch
        {
            2523 when known.Count > 0 => (Math.Min(known.Max(), 50_000u), 50_000u),                       // Gathering in the Air: any gatherer
            2525 when known.Count == 3 => (Math.Min(known.Min(), 500_000u), 500_000u),                    // Landking of the World: every gatherer
            _ => null,
        };
    }

    private bool PassesFilter(AchievementEntry e)
    {
        var cfg = plugin.Config;
        if (cfg.View == AchievementView.Targeted && !cfg.TargetedAchievements.Contains(e.Id)) return false;
        if (cfg.HideCompleted && e.Complete) return false;
        return search.Length == 0
               || e.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
               || e.Description.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private void DrawAchievementTable(JobGroup g, List<AchievementEntry> rows, List<AchievementEntry> allInGroup)
    {
        var cfg = plugin.Config;
        var s = Ui.S;

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.CheckDouble, $"Farm all unfinished##{g}"))
        {
            foreach (var e in allInGroup.Where(e => !e.Complete)) cfg.TargetedAchievements.Add(e.Id);
            cfg.Save();
        }
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Times, $"Clear##{g}"))
        {
            foreach (var e in allInGroup) cfg.TargetedAchievements.Remove(e.Id);
            cfg.Save();
        }

        if (rows.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(6);
            ImGui.TextColored(Theme.TextFaint, cfg.HideCompleted ? "Nothing left here. Everything is complete." : "Nothing matches the filter.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY
                                      | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
        using var table = ImRaii.Table($"##table{g}", 5, flags, new Vector2(0, ImGui.GetContentRegionAvail().Y));
        if (!table) return;

        var iconSize = 36 * s;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Farm", ImGuiTableColumnFlags.WidthFixed, 40 * s);
        ImGui.TableSetupColumn("##icon", ImGuiTableColumnFlags.WidthFixed, iconSize);
        ImGui.TableSetupColumn("Achievement", ImGuiTableColumnFlags.WidthStretch, 3.2f);
        ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Pts", ImGuiTableColumnFlags.WidthFixed, 32 * s);
        ImGui.TableHeadersRow();

        foreach (var e in rows)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize + 6 * s);
            using var id = ImRaii.PushId((int)e.Id);

            ImGui.TableNextColumn();
            Ui.CenterVertically(ImGui.GetFrameHeight(), iconSize);
            if (e.Complete) Ui.FaIcon(FontAwesomeIcon.CheckCircle, Theme.Gold);
            else
            {
                var targeted = cfg.TargetedAchievements.Contains(e.Id);
                if (ImGui.Checkbox("##t", ref targeted))
                {
                    if (targeted) cfg.TargetedAchievements.Add(e.Id); else cfg.TargetedAchievements.Remove(e.Id);
                    cfg.Save();
                }
            }

            ImGui.TableNextColumn();
            Ui.GameIcon(e.Icon, iconSize, e.Complete ? 1f : 0.85f);

            ImGui.TableNextColumn();
            using (ImRaii.Group())
            {
                ImGui.TextColored(e.Complete ? Theme.Gold : Theme.Text, e.Name);
                ImGui.TextColored(Theme.TextDim, e.Description);
            }
            if (ImGui.IsItemHovered())
            {
                using var tt = ImRaii.Tooltip();
                ImGui.TextUnformatted(e.Name);
                ImGui.TextColored(Theme.TextDim, $"{e.Category}  ·  id {e.Id}  ·  {e.Points} pts");
                ImGui.TextColored(Theme.TextFaint, "Right-click for options");
            }
            using (var ctx = ImRaii.ContextPopupItem($"##ctx{e.Id}"))
            {
                if (ctx)
                {
                    if (ImGui.Selectable("Hide from list")) { cfg.HiddenAchievements.Add(e.Id); cfg.Save(); }
                    if (ImGui.Selectable($"Copy id ({e.Id})")) ImGui.SetClipboardText(e.Id.ToString());
                    if (ImGui.Selectable("Copy name")) ImGui.SetClipboardText(e.Name);
                }
            }

            ImGui.TableNextColumn();
            if (e.Complete)
            {
                Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                ImGui.TextColored(Theme.Gold, "Complete");
            }
            else if (e.HasProgress)
            {
                Ui.CenterVertically(ImGui.GetTextLineHeight() + 8 * s, iconSize);
                ImGui.TextColored(Theme.TextDim, $"{e.ProgressCurrent:N0} / {e.ProgressMax:N0}");
                Ui.Bar(e.Fraction, Theme.Accent, 6 * s);
            }
            else if (SkywardProgress(e.Id) is { } sp)
            {
                Ui.CenterVertically(ImGui.GetTextLineHeight() + 8 * s, iconSize);
                ImGui.TextColored(Theme.TextDim, $"{sp.Current:N0} / {sp.Max:N0}");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Skyward score read from Flotpassant's window at your last turn-in.");
                Ui.Bar((float)sp.Current / sp.Max, Theme.Gold, 6 * s);
            }
            else
            {
                Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                ImGui.TextColored(Theme.TextFaint, plugin.Catalog.ClientDataLoaded ? "Not started" : "Sync to see");
            }

            ImGui.TableNextColumn();
            Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
            ImGui.TextColored(Theme.TextDim, e.Points.ToString());
        }
    }

    // ===================================================== Gathering

    private void DrawGathering()
    {
        var s = Ui.S;
        var cfg = plugin.Config;
        var changed = false;

        Ui.Section("What GatherBuddy is told to gather", FontAwesomeIcon.Seedling);
        ImGui.TextColored(Theme.TextDim, "Picked each run from your unfinished targets and your level on that job. Items GatherBuddy can't gather right now are left out.");
        ImGuiHelpers.ScaledDummy(2);

        ImGui.SetNextItemWidth(220 * s);
        if (ImGui.BeginCombo("##focus", cfg.Focus == FocusMode.BestValue ? "Best value (recommended)" : "Everything"))
        {
            if (ImGui.Selectable("Best value (recommended)", cfg.Focus == FocusMode.BestValue)) { cfg.Focus = FocusMode.BestValue; changed = true; }
            if (ImGui.Selectable("Everything", cfg.Focus == FocusMode.Everything)) { cfg.Focus = FocusMode.Everything; changed = true; }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Always gather clouded nodes", ref cfg.IncludeWeatherOnly);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Clouded nodes are added automatically while an \"Unclouded\" or \"Dauntless Treader\" achievement is ticked.\n"
                             + "GatherBuddy handles them its own way, including its \"reset clouded nodes\" re-entry.");
        if (changed) cfg.Save();
        ImGuiHelpers.ScaledDummy(4);

        using var scroll = ImRaii.Child("##gatherscroll", Vector2.Zero, false);
        if (!scroll) return;

        foreach (var g in GbrDiademLists.Groups)
        {
            var job = Jobs.JobOf(g) ?? 0;
            var items = GatherFocus.Select(g, cfg, plugin.Catalog);

            Ui.GameIcon(Jobs.IconOf(job), 28 * s);
            ImGui.SameLine();
            using (ImRaii.Group())
            {
                ImGui.TextColored(Theme.Text, $"{g}");
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextDim, $"Lv {GatherFocus.LevelOf(job)}  ·  {GatherFocus.Describe(g, cfg, plugin.Catalog)}");
            }

            if (items.Count == 0)
            {
                ImGui.TextColored(Theme.TextFaint, "   Nothing this job can gather right now.");
                ImGuiHelpers.ScaledDummy(8);
                continue;
            }

            const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            using (var table = ImRaii.Table($"##g{g}", 6, flags))
            {
                if (table)
                {
                    var iconSize = 26 * s;
                    ImGui.TableSetupColumn("##i", ImGuiTableColumnFlags.WidthFixed, iconSize);
                    ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 2.6f);
                    ImGui.TableSetupColumn("Grade", ImGuiTableColumnFlags.WidthFixed, 50 * s);
                    ImGui.TableSetupColumn("Skyward", ImGuiTableColumnFlags.WidthFixed, 64 * s);
                    ImGui.TableSetupColumn("Scrips", ImGuiTableColumnFlags.WidthFixed, 56 * s);
                    ImGui.TableSetupColumn("Why", ImGuiTableColumnFlags.WidthStretch, 2f);
                    ImGui.TableHeadersRow();
                    foreach (var e in items.OrderByDescending(e => e.PointsPerItem).ThenByDescending(e => e.ScripsPerItem))
                    {
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize + 4 * s);
                        ImGui.TableNextColumn();
                        Ui.GameIcon(GameState.ItemIcon(e.RawItemId), iconSize);
                        ImGui.TableNextColumn();
                        Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                        ImGui.TextColored(e.Artisanal ? Theme.Violet : Theme.Text, e.RawName.Replace("Grade 4 ", "").Replace("Grade 3 ", "").Replace("Grade 2 ", ""));
                        if (e.WeatherOnly) { ImGui.SameLine(); ImGui.TextColored(Theme.Violet, "(clouded)"); }
                        ImGui.TableNextColumn();
                        Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                        ImGui.TextColored(Theme.TextDim, $"G{e.Phase}");
                        ImGui.TableNextColumn();
                        Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                        ImGui.TextColored(e.Points > 0 ? Theme.Gold : Theme.TextFaint, $"{e.Points}/{e.Batch}");
                        ImGui.TableNextColumn();
                        Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                        ImGui.TextColored(Theme.TextDim, $"{e.Scrips}/{e.Batch}");
                        ImGui.TableNextColumn();
                        Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                        ImGui.TextColored(Theme.TextFaint, GatherFocus.Reason(e, g, plugin.Catalog));
                    }
                }
            }
            ImGuiHelpers.ScaledDummy(10);
        }
    }

    // ===================================================== Turn-in

    private void DrawTurnIn()
    {
        var s = Ui.S;
        var r = plugin.Runner;
        var cfg = plugin.Config;
        var pending = Inspection.Pending();
        var batches = pending.Sum(p => p.Batches);

        Ui.Section($"Turn-in at {cfg.InspectorNpcName}", FontAwesomeIcon.BoxOpen);
        if (ImGui.Checkbox("Turn in automatically before each re-entry", ref cfg.AutoTurnIn)) cfg.Save();
        ImGui.SameLine(ImGui.GetContentRegionMax().X - 150 * s);
        using (ImRaii.Disabled(r.Running || batches == 0 || !Zones.InFirmament(cfg)))
            if (ImGui.Button($"Turn in now ({batches})", new Vector2(150 * s, 0))) r.TurnInNow();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Zones.InFirmament(cfg) ? "Walk there and turn in every full batch." : "Only in the Firmament.");
        if (cfg.InspectorTotal.Length > 0)
            ImGui.TextColored(Theme.TextFaint, $"Resource Control total at last visit: {cfg.InspectorTotal}");
        ImGuiHelpers.ScaledDummy(4);

        // Ready to turn in
        ImGui.TextColored(Theme.Text, batches > 0 ? $"Ready: {batches} batch(es)" : "Nothing ready to turn in.");
        if (pending.Count > 0)
        {
            var estPts = pending.Sum(p => p.Batches * p.Entry.Points);
            var estScrips = pending.Sum(p => p.Batches * p.Entry.Scrips);
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextDim, $"·  about {estScrips:N0} scrips and {estPts:N0} skyward points");

            const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            using var table = ImRaii.Table("##pending", 6, flags);
            if (table)
            {
                var iconSize = 26 * s;
                ImGui.TableSetupColumn("##i", ImGuiTableColumnFlags.WidthFixed, iconSize);
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
                ImGui.TableSetupColumn("Class", ImGuiTableColumnFlags.WidthFixed, 70 * s);
                ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 50 * s);
                ImGui.TableSetupColumn("Batches", ImGuiTableColumnFlags.WidthFixed, 60 * s);
                ImGui.TableSetupColumn("Reward", ImGuiTableColumnFlags.WidthFixed, 110 * s);
                ImGui.TableHeadersRow();
                foreach (var p in pending.OrderBy(p => p.Entry.Group).ThenByDescending(p => p.Batches))
                {
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize + 4 * s);
                    ImGui.TableNextColumn();
                    Ui.GameIcon(GameState.ItemIcon(p.Entry.RawItemId), iconSize);
                    ImGui.TableNextColumn();
                    Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                    ImGui.TextColored(Theme.Text, p.Entry.RawName);
                    ImGui.TableNextColumn();
                    Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                    ImGui.TextColored(Theme.TextDim, p.Entry.Group.ToString());
                    ImGui.TableNextColumn();
                    Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                    ImGui.TextColored(Theme.TextDim, p.Have.ToString());
                    ImGui.TableNextColumn();
                    Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                    ImGui.TextColored(Theme.Text, p.Batches.ToString());
                    ImGui.TableNextColumn();
                    Ui.CenterVertically(ImGui.GetTextLineHeight(), iconSize);
                    ImGui.TextColored(Theme.Gold, $"{p.Batches * p.Entry.Scrips} sc · {p.Batches * p.Entry.Points} pt");
                }
            }
        }
        ImGuiHelpers.ScaledDummy(8);

        // This session
        Ui.Section("This session", FontAwesomeIcon.History);
        if (r.History.Count == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "No turn-ins yet this session.");
            return;
        }
        ImGui.TextColored(Theme.TextDim, $"{r.BatchesTurnedIn} inspections · {r.ItemsTurnedIn} items · {r.History.Sum(h => h.Scrips):N0} scrips");
        const ImGuiTableFlags hflags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY;
        using var ht = ImRaii.Table("##history", 4, hflags, new Vector2(0, ImGui.GetContentRegionAvail().Y));
        if (!ht) return;
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 70 * s);
        ImGui.TableSetupColumn("Class", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Items", ImGuiTableColumnFlags.WidthFixed, 60 * s);
        ImGui.TableSetupColumn("Scrips", ImGuiTableColumnFlags.WidthFixed, 60 * s);
        ImGui.TableHeadersRow();
        foreach (var h in r.History)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.TextDim, h.At.ToString("HH:mm:ss"));
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.Text, h.Group.ToString());
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.Text, h.Items.ToString());
            ImGui.TableNextColumn(); ImGui.TextColored(Theme.Gold, $"+{h.Scrips}");
        }
    }
}
