using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using DiademExplorer.Data;
using DiademExplorer.Ipc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DiademExplorer.Automation;

public enum RunState
{
    Idle,
    Starting,
    MoveToInspector,
    OpenInspector,
    TurningIn,
    MoveToNpc,
    TalkToNpc,
    WaitForDuty,
    Loading,
    SetupInDiadem,
    Gathering,
    SwitchingJob,
    WaitForEjection,
    LeavingForBreak,
    Resting,
}

/// <summary>
/// The run loop. Turns in Diadem materials at the Firmament, enters the Diadem, puts the right gatherer on,
/// lets GBR gather, rotates jobs by unfinished achievements, and goes round again when the instance ends.
/// </summary>
public sealed class DiademRunner : IDisposable
{
    // Flotpassant's "Resource Control" window is found by its buttons (see UiClicker.FindInspector).

    private readonly Configuration config;
    private readonly AchievementCatalog catalog;

    private DateTime nextTick = DateTime.MinValue;
    private DateTime stateSince = DateTime.Now;
    private DateTime sessionStart;
    private int scripsAtStart;
    private uint jobForThisRun;
    private DateTime lastProgressRefresh = DateTime.MinValue;
    private DateTime lastAction = DateTime.MinValue;

    // Short-run detection: GBR leaves the Diadem by itself when its list points elsewhere or it aborts.
    private DateTime runStartedAt;
    private int shortRunsInARow;
    private const int ShortRunSeconds = 180;
    private const int MaxShortRuns = 2;
    public string GbrStatus { get; private set; } = "";
    private string lastGbrStatus = "";
    private string lastGbrStatusKey = "";

    // Turn-in bookkeeping
    private bool turnInOnly;

    /// <summary>True at most once every <paramref name="seconds"/>; used to space out clicks and gearset swaps.</summary>
    private bool ActionReady(double seconds)
    {
        if ((DateTime.Now - lastAction).TotalSeconds < seconds) return false;
        lastAction = DateTime.Now;
        return true;
    }

    public RunState State { get; private set; } = RunState.Idle;
    public string Status { get; private set; } = "Idle";
    public bool Running => State != RunState.Idle;
    public int RunsThisSession { get; private set; }
    public int BatchesTurnedIn { get; private set; }
    public DateTime? InstanceEnteredAt { get; private set; }
    public TimeSpan SessionTime => Running ? DateTime.Now - sessionStart : TimeSpan.Zero;
    public int ScripsGained => Running || scripsAtStart > 0 ? GameActions.ItemCount(GameActions.SkybuildersScripId) - scripsAtStart : 0;

    /// <summary>The Diadem sends you out after 180 minutes.</summary>
    public static readonly TimeSpan InstanceLength = TimeSpan.FromMinutes(180);
    /// <summary>Exact time from the game's duty director when available; otherwise estimated from when we entered.</summary>
    public TimeSpan? InstanceTimeLeft =>
        Zones.InDiadem(config) && GameState.InstanceTimeLeft is { } exact ? exact
        : InstanceEnteredAt is { } t ? InstanceLength - (DateTime.Now - t) : null;

    /// <summary>One accepted inspection at Flotpassant.</summary>
    public sealed record TurnInRecord(DateTime At, JobGroup Group, int Items, int Scrips);
    public List<TurnInRecord> History { get; } = new();
    private int tiScripsBefore;
    private DateTime lastInspectorRead;

    public DiademRunner(Configuration config, AchievementCatalog catalog)
    {
        this.config = config;
        this.catalog = catalog;
        Svc.ClientState.TerritoryChanged += OnTerritoryChanged;
        if (Zones.InDiadem(config)) InstanceEnteredAt = DateTime.Now; // unknown real entry time; best guess
    }

    public void Dispose() => Svc.ClientState.TerritoryChanged -= OnTerritoryChanged;

    private void OnTerritoryChanged(uint territory)
    {
        if (Zones.InDiadem(config)) InstanceEnteredAt = DateTime.Now;
        else InstanceEnteredAt = null;
        catalog.RefreshCompletion();
    }

    // ---------------- Public control ----------------

    public void Start()
    {
        if (Running) return;
        var missing = MissingDependencies();
        if (missing.Length > 0)
        {
            Svc.Chat.PrintError($"[Diadem Explorer] Missing or disabled: {string.Join(", ", missing)}");
            return;
        }
        if (config.AutoCreateGbrLists && !GbrDiademLists.AllExist())
            Svc.Chat.Print($"[Diadem Explorer] {GbrDiademLists.CreateOrRefresh((uint)Math.Max(1, config.GbrTargetQuantity))}");

        EnsureGbrDiademOptions();

        var pre = GbrPreflight.Check(checkLists: !config.ManageGbrTargets, wantsAuger: catalog.WantsAuger,
                                     wantsClouded: config.IncludeWeatherOnly || GbrDiademLists.Groups.Any(catalog.WantsClouded));
        foreach (var w in pre.Warnings) Svc.Chat.Print($"[Diadem Explorer] Heads up: {w}");
        if (!pre.Ok)
        {
            foreach (var e in pre.Errors) Svc.Chat.PrintError($"[Diadem Explorer] {e}");
            Status = "GatherBuddy isn't set up for the Diadem";
            return;
        }
        BeginSession();
        turnInOnly = false;
        Set(RunState.Starting, "Starting");
    }

    /// <summary>Walk to the Resource Inspector and turn everything in, then stop.</summary>
    public void TurnInNow()
    {
        if (Running) return;
        if (!VNavmesh.Loaded) { Svc.Chat.PrintError("[Diadem Explorer] Turn-in needs vnavmesh."); return; }
        if (!Zones.InFirmament(config)) { Svc.Chat.PrintError("[Diadem Explorer] Go to the Firmament to turn in."); return; }
        if (Inspection.Pending().Count == 0) { Svc.Chat.Print("[Diadem Explorer] Nothing to turn in."); return; }
        BeginSession();
        turnInOnly = true;
        StartTurnIn();
    }

    private void BeginSession()
    {
        sessionStart = DateTime.Now;
        scripsAtStart = GameActions.ItemCount(GameActions.SkybuildersScripId);
        RunsThisSession = 0;
        BatchesTurnedIn = 0;
        ItemsTurnedIn = 0;
        jobForThisRun = 0;
        shortRunsInARow = 0;
        workStart = DateTime.Now;
        workFor = PlanWork();
        breakPending = false;
        RestUntil = null;
        lastGbrStatus = "";
    }

    public void Stop(string reason = "Stopped")
    {
        if (!Running) return;
        StopGathering();
        VNavmesh.Stop();
        Set(RunState.Idle, reason);
        Svc.Chat.Print($"[Diadem Explorer] {reason}");
    }

    public static string[] MissingDependencies()
    {
        var m = new List<string>();
        if (!GatherBuddyReborn.Loaded) m.Add("GatherBuddy Reborn");
        if (!VNavmesh.Loaded) m.Add("vnavmesh");
        return m.ToArray();
    }

    // ---------------- Job choice ----------------

    private bool JobEnabled(uint job) => config.Jobs.TryGetValue(job, out var s) && s.Enabled;

    private int Remaining(uint job) => Jobs.GroupOf(job) is { } g ? catalog.RemainingFor(g) : 0;

    /// <summary>Which gatherer should be on right now.</summary>
    private uint PickJob(bool newRun)
    {
        var current = GameActions.CurrentJob;
        var enabled = Jobs.Gatherers.Where(JobEnabled).ToArray();
        if (enabled.Length == 0) return current;

        switch (config.Rotation)
        {
            case RotationMode.StayOnCurrentJob:
                return Jobs.Gatherers.Contains(current) ? current : enabled[0];

            case RotationMode.RoundRobinPerRun:
                if (!newRun && jobForThisRun != 0) return jobForThisRun;
                var idx = Array.IndexOf(enabled, current);
                return enabled[(idx + 1) % enabled.Length];

            default: // NextJobWhenDone
                if (Jobs.Gatherers.Contains(current) && JobEnabled(current) && Remaining(current) > 0) return current;
                var next = enabled.FirstOrDefault(j => Remaining(j) > 0);
                return next != 0 ? next : (Jobs.Gatherers.Contains(current) ? current : enabled[0]);
        }
    }

    // ---------------- Loop ----------------

    public void Update()
    {
        if (!Running || DateTime.Now < nextTick) return;
        // Turn-in reacts to the game every 0.1 s; everything else checks four times a second.
        var fast = State is RunState.OpenInspector or RunState.TurningIn;
        nextTick = DateTime.Now.AddMilliseconds(fast ? 100 : 250);

        try { Tick(); }
        catch (Exception e)
        {
            Svc.Log.Error(e, "Run loop error");
            Stop($"Stopped after an error: {e.Message}");
        }
    }

    private void Tick()
    {
        if (!turnInOnly && StopConditionHit(out var why)) { Stop(why); return; }

        switch (State)
        {
            case RunState.Starting:
                if (!GameActions.PlayerReady) return;
                if (Zones.InDiadem(config)) { Set(RunState.SetupInDiadem, "Already in the Diadem"); return; }
                if (Zones.InFirmament(config)) { FirmamentChores(); return; }
                Stop("Go to the Firmament (or into the Diadem) and press Start again.");
                return;

            // ---------- Turn-in ----------

            case RunState.MoveToInspector:
                if (MoveToNpc(config.InspectorNpcName, out var arrived, out var error))
                {
                    if (arrived) Set(RunState.OpenInspector, $"Talking to {config.InspectorNpcName}");
                    return;
                }
                FailTurnIn(error);
                return;

            case RunState.OpenInspector:
                if (UiClicker.InspectorOpen(config))
                {
                    Svc.Log.Debug(UiClicker.DumpInspector(config)); // window layout, for tuning
                    Set(RunState.TurningIn, "Turning in materials");
                    return;
                }
                if (HandleTalk()) return;
                if (GameActions.IsOpen("SelectString")) { PickInspectionMenuLine("SelectString"); return; }
                if (GameActions.IsOpen("SelectIconString")) { PickInspectionMenuLine("SelectIconString"); return; }
                if (GameActions.IsOpen("SelectYesno")) { GameActions.SelectYes(); return; }
                if (!GameActions.Busy && ActionReady(3))
                {
                    var npc = GameActions.FindNpc(config.InspectorNpcName);
                    if (npc == null)
                        Svc.Log.Information($"[Runner] {config.InspectorNpcName} isn't in the object table (not loaded or not targetable).");
                    else
                    {
                        Svc.Log.Information($"[Runner] Interacting with {npc.Name} at {GameActions.DistanceTo(npc):N1}y");
                        GameActions.Interact(npc);
                    }
                }
                if (ActionReady(3)) Svc.Log.Information($"[Runner] Waiting for the inspection window. {GameActions.DialogSnapshot()}");
                if (Elapsed > 30) FailTurnIn($"{config.InspectorNpcName}'s window didn't open. {GameActions.DialogSnapshot()}");
                return;

            case RunState.TurningIn:
                TurnInStep();
                return;

            // ---------- Entry ----------

            case RunState.MoveToNpc:
                if (MoveToNpc(config.EntryNpcName, out var atNpc, out var err))
                {
                    if (atNpc) Set(RunState.TalkToNpc, $"Talking to {config.EntryNpcName}");
                    return;
                }
                Stop(err);
                return;

            case RunState.TalkToNpc:
            {
                if (HandleTalk()) return;
                // Entry menu and prompts are answered here.
                if (GameActions.IsOpen("SelectString")) { GameActions.SelectString(config.EntryMenuIndex); return; }
                if (GameActions.IsOpen("SelectYesno")) { GameActions.SelectYes(); return; }
                if (GameActions.QueuedOrPopped || GameActions.IsOpen("ContentsFinderConfirm"))
                {
                    Set(RunState.WaitForDuty, "Waiting for the Diadem");
                    return;
                }
                if (!GameActions.Busy && Elapsed > 1 && ActionReady(4))
                {
                    var npc = GameActions.FindNpc(config.EntryNpcName);
                    if (npc != null) GameActions.Interact(npc);
                }
                if (Elapsed > 45) Set(RunState.MoveToNpc, "Retrying entry");
                return;
            }

            case RunState.WaitForDuty:
                if (GameActions.IsOpen("ContentsFinderConfirm")) { GameActions.CommenceDuty(); return; }
                if (Zones.InDiadem(config)) { Set(RunState.Loading, "Loading"); return; }
                if (!GameActions.QueuedOrPopped && Elapsed > 15 && !Svc.Condition[ConditionFlag.BetweenAreas])
                    Set(RunState.MoveToNpc, "Queue dropped, retrying");
                if (Elapsed > 600) Stop("Queue took longer than 10 minutes.");
                return;

            // ---------- In the Diadem ----------

            case RunState.Loading:
                if (!GameActions.PlayerReady || !Zones.InDiadem(config)) return;
                RunsThisSession++;
                runStartedAt = DateTime.Now;
                diademItemsAtRunStart = DiademItemsInBags();
                Set(RunState.SetupInDiadem, $"Run {RunsThisSession} started");
                return;

            case RunState.SetupInDiadem:
            {
                if (!GameActions.PlayerReady) return;
                var want = PickJob(newRun: true);
                jobForThisRun = want;
                if (GameActions.CurrentJob != want) { Set(RunState.SwitchingJob, $"Switching to {Jobs.Abbrev[want]}"); return; }
                ApplyJobPlugins(want);
                if (!StartGathering(want)) return;
                catalog.StartProgressRequests(onlyTargeted: true);
                Set(RunState.Gathering, $"Gathering as {Jobs.Abbrev[want]}");
                return;
            }

            case RunState.SwitchingJob:
            {
                StopGathering();
                if (GameActions.Busy || Svc.Condition[ConditionFlag.InCombat]) return;
                VNavmesh.Stop();
                var want = jobForThisRun != 0 ? jobForThisRun : PickJob(false);
                if (GameActions.CurrentJob == want)
                {
                    ApplyJobPlugins(want);
                    if (!StartGathering(want)) return;
                    Set(RunState.Gathering, $"Gathering as {Jobs.Abbrev[want]}");
                    return;
                }
                if (ActionReady(3) && !GameActions.EquipGearsetFor(want, config.Jobs[want].GearsetNumber))
                {
                    Stop($"No gearset found for {Jobs.Abbrev[want]}.");
                    return;
                }
                if (Elapsed > 30) Stop($"Couldn't change to {Jobs.Abbrev[want]}.");
                return;
            }

            case RunState.LeavingForBreak:
                if (!Zones.InDiadem(config)) { Set(RunState.WaitForEjection, "Left the Diadem for a break"); return; }
                if (GameState.CanLeaveDuty && ActionReady(3)) GameState.LeaveDuty();
                if (Elapsed > 60) Stop("Couldn't leave the Diadem for a break.");
                return;

            case RunState.Resting:
                if (RestUntil is { } until && DateTime.Now < until)
                {
                    Status = $"Resting · back at {until:HH:mm} (in {Math.Ceiling((until - DateTime.Now).TotalMinutes)} min)";
                    return;
                }
                RestUntil = null;
                workStart = DateTime.Now;
                workFor = PlanWork();
                Svc.Chat.Print("[Diadem Explorer] Break over, back to the Diadem.");
                Set(RunState.MoveToNpc, $"Break over: heading to {config.EntryNpcName}");
                return;

            case RunState.Gathering:
            {
                if (!Zones.InDiadem(config))
                {
                    // Instance timer ended, or GatherBuddy (or the player) left.
                    StopGathering();
                    var lasted = runStartedAt == default ? TimeSpan.MaxValue : DateTime.Now - runStartedAt;
                    Svc.Log.Information($"[Runner] Left the Diadem after {lasted.TotalSeconds:N0}s. Last GatherBuddy status: '{lastGbrStatus}'");
                    // A short run that still gathered something is fine (e.g. GatherBuddy resetting clouded nodes).
                    var gathered = DiademItemsInBags() > diademItemsAtRunStart;
                    shortRunsInARow = lasted.TotalSeconds < ShortRunSeconds && !gathered ? shortRunsInARow + 1 : 0;
                    if (shortRunsInARow >= MaxShortRuns)
                    {
                        Stop($"GatherBuddy left the Diadem {shortRunsInARow} runs in a row within {ShortRunSeconds / 60} minutes. "
                             + $"Its last status was \"{lastGbrStatus}\". "
                             + (config.ManageGbrTargets ? "" : "Make sure its auto-gather list has only Diadem items for this job, and ")
                             + "turn off \"Re-enter the Diadem to reset clouded nodes\" in GatherBuddy if you don't want it to leave.");
                        return;
                    }
                    if (config.ReenterOnInstanceEnd || config.AutoTurnIn)
                        Set(RunState.WaitForEjection, "Instance ended");
                    else
                        Stop("Instance ended.");
                    return;
                }

                // Built-in break: stop gathering, leave, turn in, rest, then carry on.
                if (config.BreaksEnabled && !breakPending && DateTime.Now - workStart >= workFor)
                {
                    breakPending = true;
                    StopGathering();
                    Svc.Chat.Print($"[Diadem Explorer] Break time after {(int)(DateTime.Now - workStart).TotalMinutes} min: leaving, turning in, then resting.");
                    Set(RunState.LeavingForBreak, "Break time: leaving the Diadem");
                    return;
                }

                GbrStatus = GatherBuddyReborn.StatusText();
                // Compare without numbers: "Moving to next Diadem node (273y)" changes every step.
                var statusKey = System.Text.RegularExpressions.Regex.Replace(GbrStatus, @"\d+", "#");
                if (GbrStatus.Length > 0 && statusKey != lastGbrStatusKey)
                {
                    lastGbrStatusKey = statusKey;
                    Svc.Log.Information($"[Runner] GatherBuddy: {GbrStatus}");
                }
                if (GbrStatus.Length > 0) lastGbrStatus = GbrStatus;

                if ((DateTime.Now - lastProgressRefresh).TotalMinutes > 5)
                {
                    lastProgressRefresh = DateTime.Now;
                    catalog.RefreshCompletion();
                    catalog.StartProgressRequests(onlyTargeted: true);
                }

                if (config.Rotation == RotationMode.NextJobWhenDone)
                {
                    var want = PickJob(false);
                    if (want != GameActions.CurrentJob)
                    {
                        jobForThisRun = want;
                        Set(RunState.SwitchingJob, $"{Jobs.Abbrev[GameActions.CurrentJob]} done, switching to {Jobs.Abbrev[want]}");
                        return;
                    }
                }

                if (!GatherBuddyReborn.IsAutoGatherEnabled() && !GameActions.Busy && Elapsed > 10 && ActionReady(10))
                {
                    // GBR stops itself when its targets are met or something went wrong; hand it the job again.
                    if (StartGathering(GameActions.CurrentJob)) Status = "Restarted GatherBuddy";
                }
                return;
            }

            case RunState.WaitForEjection:
                if (!GameActions.PlayerReady) return;
                if (Zones.InFirmament(config)) { FirmamentChores(); return; }
                if (Elapsed > 120) Stop("Not back in the Firmament after the instance ended.");
                return;
        }
    }

    // ---------------- Firmament ----------------

    /// <summary>In the Firmament: turn in if there's anything, then re-enter (or stop).</summary>
    private void FirmamentChores()
    {
        if (config.AutoTurnIn && Inspection.Pending().Count > 0)
        {
            StartTurnIn();
            return;
        }
        AfterTurnIn();
    }

    private void StartTurnIn()
    {
        ResetTurnInSteps();
        Set(RunState.MoveToInspector, $"Heading to {config.InspectorNpcName}");
    }

    private void AfterTurnIn()
    {
        if (turnInOnly) { Stop($"Turn-in finished: {BatchesTurnedIn} inspection(s), {ItemsTurnedIn} items."); return; }
        if (breakPending) { StartRest(); return; }
        if (config.StopAfterRuns > 0 && RunsThisSession >= config.StopAfterRuns) { Stop($"Finished {RunsThisSession} runs."); return; }
        if (RunsThisSession > 0 && !config.ReenterOnInstanceEnd) { Stop("Instance ended."); return; }
        Set(RunState.MoveToNpc, $"Heading to {config.EntryNpcName}");
    }

    private void FailTurnIn(string why)
    {
        Svc.Chat.PrintError($"[Diadem Explorer] Turn-in skipped: {why}");
        CloseInspector();
        AfterTurnIn();
    }

    private unsafe void CloseInspector()
    {
        var addon = UiClicker.FindInspector(config);
        if (addon != null) addon->Close(true);
    }

    private unsafe void PickInspectionMenuLine(string addonName)
    {
        // Choose the menu line that mentions inspection; otherwise the first line.
        var addon = GameActions.Addon(addonName);
        var index = 0;
        var allRows = new List<string>();
        foreach (var l in UiClicker.Components(addon, ComponentType.List))
        {
            var rows = UiClicker.Rows((AtkComponentList*)l);
            allRows.AddRange(rows);
            var hit = rows.FindIndex(r => r.Contains("inspect", StringComparison.OrdinalIgnoreCase));
            if (hit >= 0) { index = hit; break; }
        }
        if (!ActionReady(1)) return;
        Svc.Log.Information($"[Runner] {addonName} menu: [{string.Join(" / ", allRows)}] → picking line {index}");
        GameActions.Callback(addonName, true, index);
    }

    // ---------------- Resource Control window ----------------
    //
    // Flotpassant's window ("Resource Control") has job tabs (Miner, Botanist, Fisher), five slots,
    // an "Auto-submit" button that fills up to five items, and "Request Inspection". So per job:
    // tab → Auto-submit → Request Inspection → check the bags went down → repeat, then the next job.

    private enum TurnInStepKind { SelectTab, VerifyTab, AutoSubmit, Request, Verify }

    private TurnInStepKind tiStep;
    private JobGroup tiGroup;
    private int tiCountBefore;
    private int tiFailures;
    private int tiAutoSubmitTries;
    private int tiTabTry;
    private int tiReopens;
    public int ItemsTurnedIn { get; private set; }

    private static int TabIndexOf(JobGroup g) => g switch { JobGroup.Miner => 0, JobGroup.Botanist => 1, _ => 2 };
    private readonly HashSet<JobGroup> tiDoneGroups = new();

    /// <summary>
    /// Saves what Flotpassant's window shows about the selected job: its skyward score ("Accumulated Score",
    /// value 3) and the "Total" line (value 4). Read at most once a second.
    /// </summary>
    private unsafe void CacheInspectorInfo(FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase* addon)
    {
        if ((DateTime.Now - lastInspectorRead).TotalSeconds < 1) return;
        lastInspectorRead = DateTime.Now;
        if (UiClicker.ReadInspector(addon) is not { } info) return;

        var job = info.Tab switch { 0 => Jobs.MIN, 1 => Jobs.BTN, 2 => Jobs.FSH, _ => 0u };
        var changed = false;
        if (job != 0 && (!config.SkywardScores.TryGetValue(job, out var old) || old != info.Score))
        {
            config.SkywardScores[job] = info.Score;
            changed = true;
        }
        if (info.Total.Length > 0 && info.Total != config.InspectorTotal)
        {
            config.InspectorTotal = info.Total;
            changed = true;
        }
        if (changed) config.Save();
    }

    private void ResetTurnInSteps()
    {
        tiStep = TurnInStepKind.SelectTab;
        tiFailures = 0;
        tiDoneGroups.Clear();
        tiReopens = 0;
    }

    /// <summary>Safety-net timeout for the step that's waiting on the game; steps move on as soon as it reacts.</summary>
    private DateTime tiDeadline;

    private void WaitAtMost(double seconds) => tiDeadline = DateTime.Now.AddSeconds(seconds);
    private bool TimedOut => DateTime.Now > tiDeadline;

    /// <summary>
    /// One tick of the turn-in, checked every 0.1 s. Each step moves on the moment the game is ready
    /// (button lit, bags emptied) instead of waiting a fixed time; the deadlines only catch a stuck step.
    /// </summary>
    private unsafe void TurnInStep()
    {
        if (GameActions.IsOpen("SelectYesno")) { if (ActionReady(0.3)) GameActions.SelectYes(); return; }

        var addon = UiClicker.FindInspector(config);
        if (addon == null)
        {
            if (Elapsed > 5) Set(RunState.OpenInspector, "Reopening the inspection window");
            return;
        }
        CacheInspectorInfo(addon);
        if (Elapsed > 300) { FailTurnIn("took longer than 5 minutes."); return; }

        switch (tiStep)
        {
            case TurnInStepKind.SelectTab:
            {
                var next = Inspection.PendingNow().Select(p => p.Entry.Group).Distinct()
                                     .Where(g => (g is JobGroup.Miner or JobGroup.Botanist or JobGroup.Fisher) && !tiDoneGroups.Contains(g))
                                     .OrderBy(g => g).ToList();
                if (next.Count == 0)
                {
                    CloseInspector();
                    Svc.Chat.Print($"[Diadem Explorer] Turn-in done: {BatchesTurnedIn} inspection(s), {ItemsTurnedIn} items this session.");
                    AfterTurnIn();
                    return;
                }
                tiGroup = next[0];
                tiTabTry = 0;
                tiFailures = 0;
                tiAutoSubmitTries = 0;
                Status = $"Turning in {tiGroup} materials";
                tiStep = TurnInStepKind.VerifyTab;
                WaitAtMost(0);
                return;
            }

            case TurnInStepKind.VerifyTab:
            {
                // The window says which job tab is showing (value 1: 0 Miner, 1 Botanist, 2 Fisher).
                var wanted = TabIndexOf(tiGroup);
                if (UiClicker.CurrentTab(addon) == wanted)
                {
                    tiStep = TurnInStepKind.AutoSubmit;
                    return;
                }
                if (!TimedOut) return; // a tab click is still landing

                // The tab icons come in reverse order, so try "2 - wanted" first, then the rest.
                var tabs = UiClicker.Components(addon, ComponentType.RadioButton);
                if (tabs.Count == 0 || tiTabTry >= tabs.Count + 1)
                {
                    Svc.Chat.PrintError($"[Diadem Explorer] Couldn't switch the inspection window to {tiGroup}; skipping it.");
                    tiDoneGroups.Add(tiGroup);
                    tiStep = TurnInStepKind.SelectTab;
                    return;
                }
                // First try: tell the agent directly. After that, click the tab icons.
                if (tiTabTry == 0 && UseNative && InspectionAgent.SelectTab(wanted))
                {
                    tiTabTry++;
                    WaitAtMost(1);
                    return;
                }
                var order = new[] { tabs.Count - 1 - wanted, wanted }.Concat(Enumerable.Range(0, tabs.Count))
                                                                   .Where(i => i >= 0 && i < tabs.Count).Distinct().ToList();
                var pick = order[tiTabTry % order.Count];
                UiClicker.Click(addon, (AtkComponentButton*)tabs[pick]);
                tiTabTry++;
                WaitAtMost(1);
                return;
            }

            case TurnInStepKind.AutoSubmit:
            {
                var btn = UiClicker.FindButton(addon, config.AutoSubmitText);
                if (btn == null)
                {
                    FailTurnIn($"no \"{config.AutoSubmitText}\" button found. {UiClicker.DumpAddon(addon)}");
                    return;
                }
                if (!btn->IsEnabled)
                {
                    // Greyed out: nothing (more) on this tab, or the window is showing the last results.
                    FinishGroupOrReopen();
                    return;
                }
                if (!(UseNative && InspectionAgent.AutoSubmit())) UiClicker.Click(addon, btn);
                tiAutoSubmitTries++;
                tiStep = TurnInStepKind.Request;
                WaitAtMost(1.5);
                return;
            }

            case TurnInStepKind.Request:
            {
                var btn = UiClicker.FindButton(addon, config.RequestInspectionText);
                if (btn == null || !btn->IsEnabled)
                {
                    if (!TimedOut) return; // slots are still filling
                    Svc.Log.Information($"[Runner] Request Inspection stayed off after Auto-submit try {tiAutoSubmitTries}.");
                    FallBackToClicks("Auto-submit didn't fill the slots");
                    if (tiAutoSubmitTries < 2) { tiStep = TurnInStepKind.AutoSubmit; return; }
                    FinishGroupOrReopen();
                    return;
                }
                tiCountBefore = DiademItemsInBags();
                tiScripsBefore = GameState.Scrips;
                if (!(UseNative && InspectionAgent.RequestInspection())) UiClicker.Click(addon, btn);
                tiStep = TurnInStepKind.Verify;
                WaitAtMost(3);
                return;
            }

            case TurnInStepKind.Verify:
            {
                var now = DiademItemsInBags();
                if (now < tiCountBefore)
                {
                    BatchesTurnedIn++;
                    ItemsTurnedIn += tiCountBefore - now;
                    History.Insert(0, new TurnInRecord(DateTime.Now, tiGroup, tiCountBefore - now, Math.Max(0, GameState.Scrips - tiScripsBefore)));
                    if (History.Count > 50) History.RemoveAt(History.Count - 1);
                    tiFailures = 0;
                    Status = $"Inspected {tiCountBefore - now} {tiGroup} items";
                    Svc.Log.Information($"[Runner] Inspection accepted: {tiCountBefore - now} items ({tiGroup}).");
                    // Nothing left for this job? Move straight on instead of trying Auto-submit again.
                    FinishGroupOrReopen();
                    return;
                }
                if (!TimedOut) return; // waiting for the bags to update

                FallBackToClicks("the inspection didn't empty the bags");
                if (++tiFailures >= 2)
                {
                    Svc.Chat.PrintError($"[Diadem Explorer] Inspection for {tiGroup} didn't go through; moving on. Details in /xllog.");
                    Svc.Log.Warning($"[Runner] Inspection didn't change the bags. {UiClicker.DumpAddon(addon)}");
                    tiDoneGroups.Add(tiGroup);
                    tiStep = TurnInStepKind.SelectTab;
                    return;
                }
                tiAutoSubmitTries = 0;
                tiStep = TurnInStepKind.AutoSubmit;
                return;
            }
        }
    }

    /// <summary>
    /// After an inspection (or when Auto-submit is greyed out): if this job has no full batches left, go to the
    /// next job; otherwise (more than five kinds of item) close and reopen the window, which re-enables Auto-submit.
    /// </summary>
    /// <summary>Direct agent calls unless they've failed this session (then the window's buttons are clicked).</summary>
    private bool UseNative => config.NativeTurnIn && !nativeFailed;
    private bool nativeFailed;

    private void FallBackToClicks(string why)
    {
        if (!UseNative) return;
        nativeFailed = true;
        Svc.Log.Warning($"[Runner] Direct agent call didn't work ({why}); using button clicks for the rest of this session.");
    }

    private void FinishGroupOrReopen()
    {
        if (Inspection.PendingNow().Any(p => p.Entry.Group == tiGroup) && tiReopens < 3)
        {
            tiReopens++;
            Svc.Log.Information($"[Runner] {tiGroup} still has items; reopening the window ({tiReopens}).");
            CloseInspector();
            tiStep = TurnInStepKind.SelectTab;
            Set(RunState.OpenInspector, "Reopening the inspection window");
            return;
        }
        Svc.Log.Information($"[Runner] {tiGroup} done.");
        tiDoneGroups.Add(tiGroup);
        tiStep = TurnInStepKind.SelectTab;
    }

    // ---------------- NPC dialogue ----------------

    private DateTime talkSince = DateTime.MinValue;
    private bool talkWarned;

    /// <summary>
    /// Advances an NPC greeting ("Talk" window) so the menu or window behind it can appear.
    /// Returns true while a dialogue line is showing.
    /// </summary>
    private bool HandleTalk()
    {
        if (!GameActions.IsOpen("Talk"))
        {
            talkSince = DateTime.MinValue;
            talkWarned = false;
            return false;
        }
        if (talkSince == DateTime.MinValue) talkSince = DateTime.Now;
        if (ActionReady(0.4)) GameActions.AdvanceTalk();
        if (!talkWarned && (DateTime.Now - talkSince).TotalSeconds > 6)
        {
            talkWarned = true;
            Svc.Log.Warning("[Runner] An NPC dialogue line isn't advancing. Events it received are in the log as [Window event] Talk.");
        }
        return true;
    }

    // ---------------- Movement ----------------

    /// <summary>
    /// Walks to a named NPC. Returns false with an error when it can't; arrived = true once within talking range.
    /// Uses the game data position when the NPC isn't loaded in yet.
    /// </summary>
    private bool MoveToNpc(string name, out bool arrived, out string error)
    {
        arrived = false;
        error = "";
        var npc = GameActions.FindNpc(name);
        if (npc != null && GameActions.DistanceTo(npc) <= 4f)
        {
            VNavmesh.Stop();
            arrived = true;
            return true;
        }

        var dest = npc?.Position ?? NpcLocator.Find(name, Zones.Current);
        if (dest == null)
        {
            if (Elapsed > 10) { error = $"Can't find {name}."; return false; }
            return true;
        }

        if (!VNavmesh.IsRunning() && VNavmesh.IsReady() && ActionReady(1))
            VNavmesh.PathfindAndMoveTo(dest.Value, false);
        if (Elapsed > 120) { error = $"Took too long to reach {name}."; return false; }
        return true;
    }

    // ---------------- Misc ----------------

    private int diademItemsAtRunStart;

    /// <summary>Total Diadem materials in the bags (all grades), to tell whether a run gathered anything.</summary>
    private static int DiademItemsInBags() => Inspection.Entries.Sum(e => GameActions.ItemCount(e.RawItemId));

    // ---------------- Breaks ----------------

    private readonly Random rng = new();
    private DateTime workStart = DateTime.Now;
    private TimeSpan workFor = TimeSpan.FromHours(1);
    private bool breakPending;

    /// <summary>When resting: when the break ends.</summary>
    public DateTime? RestUntil { get; private set; }

    /// <summary>Time left until the next break, while breaks are on and a run is going.</summary>
    public TimeSpan? NextBreakIn =>
        config.BreaksEnabled && Running && State != RunState.Resting && !breakPending
            ? workStart + workFor - DateTime.Now
            : null;

    private double Vary(double minutes) => config.BreakVary ? minutes * (0.85 + rng.NextDouble() * 0.3) : minutes;

    private TimeSpan PlanWork() => TimeSpan.FromMinutes(Math.Clamp(Vary(config.BreakWorkMinutes), 30, 120));
    private TimeSpan PlanRest() => TimeSpan.FromMinutes(Math.Clamp(Vary(config.BreakRestMinutes), 15, 30));

    private void StartRest()
    {
        breakPending = false;
        RestUntil = DateTime.Now + PlanRest();
        Svc.Chat.Print($"[Diadem Explorer] Resting until {RestUntil:HH:mm}.");
        Set(RunState.Resting, $"Resting · back at {RestUntil:HH:mm}");
    }

    // ---------------- GatherBuddy ----------------

    /// <summary>Switches on GatherBuddy's Diadem options (auger, windmire jumps) when allowed; reports what happened in chat.</summary>
    private void EnsureGbrDiademOptions()
    {
        foreach (var option in new[] { GbrSettings.AetherCannon, GbrSettings.WindmireJumps })
        {
            if (GbrSettings.Get(option) == true) continue;
            if (config.AutoEnableGbrDiademOptions && GbrSettings.TurnOn(option))
                Svc.Chat.Print($"[Diadem Explorer] Turned on GatherBuddy's \"{GbrSettings.Label(option)}\".");
            else
                Svc.Chat.Print($"[Diadem Explorer] Heads up: GatherBuddy's \"{GbrSettings.Label(option)}\" is off. Turn it on in {GbrSettings.WhereToFind}.");
        }
    }

    private bool gatherRunActive;

    /// <summary>
    /// Hands GatherBuddy this job's Diadem materials (managed mode) or just turns auto-gather on (your own lists).
    /// Stops the session with a reason when GatherBuddy refuses.
    /// </summary>
    private bool StartGathering(uint job)
    {
        if (!config.ManageGbrTargets)
        {
            GatherBuddyReborn.SetAutoGatherEnabled(true);
            return true;
        }

        if (Jobs.GroupOf(job) is not { } group)
        {
            Stop($"{Jobs.Abbrev.GetValueOrDefault(job, job.ToString())} isn't a gatherer.");
            return false;
        }
        var items = GbrDiademLists.FocusedItemsFor(group, config, catalog);
        if (items.Count == 0)
        {
            Stop($"{group} can't gather any Diadem materials at its current level.");
            return false;
        }
        Svc.Log.Information($"[Runner] {group} focus: {string.Join(", ", GatherFocus.Select(group, config, catalog).Select(e => e.RawName))}");

        var (ok, message) = GatherBuddyReborn.StartRun($"Diadem {group}", items);
        if (!ok)
        {
            Stop($"GatherBuddy wouldn't start: {message}");
            return false;
        }
        if (message.Length > 0) Svc.Log.Information($"[Runner] {message}");
        gatherRunActive = true;
        return true;
    }

    private void StopGathering()
    {
        if (!gatherRunActive && !GatherBuddyReborn.IsAutoGatherEnabled()) return;
        if (config.ManageGbrTargets) GatherBuddyReborn.StopRun(); // GBR restores the user's own lists
        GatherBuddyReborn.SetAutoGatherEnabled(false);
        gatherRunActive = false;
    }

    private void ApplyJobPlugins(uint job)
    {
        if (job != Jobs.FSH || !AutoHook.Loaded) return;
        var preset = config.Jobs[job].AutoHookPreset;
        if (!string.IsNullOrWhiteSpace(preset)) AutoHook.SetPreset(preset);
        AutoHook.SetPluginState(true);
    }

    private bool StopConditionHit(out string why)
    {
        why = "";
        if (config.StopAfterMinutes > 0 && SessionTime.TotalMinutes >= config.StopAfterMinutes)
        { why = $"Reached {config.StopAfterMinutes} minutes."; return true; }
        if (State == RunState.Gathering && GameActions.FreeInventorySlots < config.StopWhenFreeSlotsBelow)
        { why = "Inventory almost full."; return true; }
        if (config.StopWhenAllTargetsDone && catalog.ClientDataLoaded && catalog.Targeted.Any()
            && Jobs.Gatherers.Where(JobEnabled).All(j => Remaining(j) == 0)
            && State is not (RunState.MoveToInspector or RunState.OpenInspector or RunState.TurningIn))
        { why = "Every targeted gatherer achievement is complete!"; return true; }
        return false;
    }

    private double Elapsed => (DateTime.Now - stateSince).TotalSeconds;

    private void Set(RunState s, string status)
    {
        State = s;
        Status = status;
        stateSince = DateTime.Now;
        if (s != RunState.Gathering) GbrStatus = "";
        Svc.Log.Information($"[Runner] {s}: {status}");
        if (config.EchoStatusToChat && s != RunState.Idle) Svc.Chat.Print($"[Diadem Explorer] {status}");
    }
}
