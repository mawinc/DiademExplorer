using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace DiademExplorer;

public enum RotationMode
{
    /// <summary>Stay on the job you start with.</summary>
    StayOnCurrentJob,
    /// <summary>Move on to the next enabled job once all of this job's targeted achievements are done.</summary>
    NextJobWhenDone,
    /// <summary>Switch job every time the Diadem instance is re-entered.</summary>
    RoundRobinPerRun,
}

public enum AchievementView
{
    All,
    Targeted,
}

[Serializable]
public class JobSettings
{
    public bool Enabled = true;
    /// <summary>Gearset number as in /gearset change N. 0 = first gearset found for the job.</summary>
    public int GearsetNumber = 0;
    /// <summary>AutoHook preset name for Fisher; blank = leave AutoHook as it is.</summary>
    public string AutoHookPreset = string.Empty;
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // ---- Achievements ----
    /// <summary>Achievement ids ticked as "farm toward this".</summary>
    public HashSet<uint> TargetedAchievements = new();
    /// <summary>Achievement ids added by hand that the keyword scan missed.</summary>
    public HashSet<uint> ExtraAchievements = new();
    /// <summary>Scanned achievement ids the user hid from the list.</summary>
    public HashSet<uint> HiddenAchievements = new();
    public bool HideCompleted = false;
    public AchievementView View = AchievementView.All;
    /// <summary>On first scan, tick every incomplete achievement.</summary>
    public bool AutoTargetAllIncomplete = true;
    public bool FirstScanDone = false;

    // ---- Run control ----
    public RotationMode Rotation = RotationMode.NextJobWhenDone;
    public Dictionary<uint, JobSettings> Jobs = new()
    {
        [16] = new JobSettings(), // MIN
        [17] = new JobSettings(), // BTN
        [18] = new JobSettings(), // FSH
    };
    public bool ReenterOnInstanceEnd = true;
    public int StopAfterRuns = 0;          // 0 = never
    public int StopAfterMinutes = 0;       // 0 = never
    public int StopWhenFreeSlotsBelow = 5;
    public bool StopWhenAllTargetsDone = true;
    public bool EchoStatusToChat = false;

    // ---- Breaks ----
    /// <summary>Take a break now and then: stop gathering, leave, turn in, rest, then carry on.</summary>
    public bool BreaksEnabled = false;
    /// <summary>Minutes of gathering before a break (30 to 120).</summary>
    public int BreakWorkMinutes = 60;
    /// <summary>Minutes of rest (15 to 30).</summary>
    public int BreakRestMinutes = 20;
    /// <summary>Vary both times a little each break, so they aren't exactly the same every time.</summary>
    public bool BreakVary = true;

    // ---- Entry ----
    /// <summary>Name of the Diadem entry NPC in the Firmament (client language).</summary>
    public string EntryNpcName = "Aurvael";
    /// <summary>Which line of the NPC's menu starts the Diadem entry (0 = first line).</summary>
    public int EntryMenuIndex = 0;
    /// <summary>0 = auto-detect. Set from Settings with "Use current zone" if detection misses.</summary>
    public uint DiademTerritoryOverride = 0;
    public uint FirmamentTerritoryOverride = 0;

    // ---- GatherBuddy ----
    /// <summary>Each run, tell GatherBuddy exactly which Diadem items to gather for the current job.</summary>
    public bool ManageGbrTargets = true;
    /// <summary>Create the "Diadem - Miner/Botanist/Fisher" lists in GatherBuddy when they're missing.</summary>
    public bool AutoCreateGbrLists = true;
    /// <summary>Target amount per item (high = keep gathering for the whole run).</summary>
    public int GbrTargetQuantity = 9999;
    /// <summary>On Start, switch on GatherBuddy's "Diadem auto-aethercannon" and "Diadem windmire jumps" if they're off.</summary>
    public bool AutoEnableGbrDiademOptions = true;
    /// <summary>Which Diadem materials to go for each run.</summary>
    public Data.FocusMode Focus = Data.FocusMode.BestValue;
    /// <summary>Also go for umbral items (only appear during umbral weather; +2 points per batch).</summary>
    public bool IncludeWeatherOnly = false;

    // ---- Turn-in (Resource Inspector in the Firmament) ----
    /// <summary>Turn in Diadem materials at the Firmament before every re-entry.</summary>
    public bool AutoTurnIn = true;
    public string InspectorNpcName = "Flotpassant";
    /// <summary>Button texts in Flotpassant's Resource Control window (change for non-English clients).</summary>
    public string AutoSubmitText = "Auto-submit";
    public string RequestInspectionText = "Request Inspection";
    /// <summary>Send the window's commands straight to the game's inspection agent instead of clicking its buttons.</summary>
    public bool NativeTurnIn = true;

    /// <summary>Skyward score per class (job id), read from Flotpassant's window ("Accumulated Score") at each turn-in.</summary>
    public Dictionary<uint, uint> SkywardScores = new();
    /// <summary>The "Total x/y" line from Flotpassant's window, as last seen.</summary>
    public string InspectorTotal = string.Empty;

    // ---- UI ----
    public bool UseTheme = true;
    public bool ShowOverlay = true;
    public bool LockOverlay = false;

    public void Save() => Svc.PluginInterface.SavePluginConfig(this);
}
