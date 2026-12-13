using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;
using GameAchievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace DiademExplorer.Data;

public sealed class AchievementEntry
{
    public uint Id;
    public string Name = "";
    public string Description = "";
    public string Category = "";
    public uint Icon;
    public int Points;
    public byte Type;
    public JobGroup Group;

    // Live state, filled from the character
    public bool Complete;
    public uint ProgressCurrent;
    public uint ProgressMax;
    public bool HasProgress => ProgressMax > 0;
    public float Fraction => Complete ? 1f : HasProgress ? Math.Clamp((float)ProgressCurrent / ProgressMax, 0, 1) : 0f;
}

public enum SyncState
{
    Idle,
    LoadingCompletion,
    LoadingProgress,
}

/// <summary>
/// Finds every Diadem / Ishgardian Restoration achievement in the game data and reads completion and
/// progress counters from the logged-in character.
/// </summary>
public sealed class AchievementCatalog
{
    private static readonly string[] MatchWords =
    {
        "Diadem", "Skybuilder", "Firmament", "Ishgardian Restoration",
        "skyward score", "clouded", "aetheromatic auger", "Kupo of Fortune", "Skyrise", "umbral",
    };

    /// <summary>
    /// Restoration achievements by id, checked against the game files. Keeps them in the list on non-English
    /// clients, where the keyword search finds nothing.
    /// </summary>
    private static readonly HashSet<uint> KnownIds = BuildKnownIds();

    private static HashSet<uint> BuildKnownIds()
    {
        var s = new HashSet<uint>();
        void Range(uint from, uint to) { for (var i = from; i <= to; i++) s.Add(i); }
        Range(2489, 2526); // Skyward score: per class, Crafting/Gathering in the Air, Hand/Landking, Castle in the Sky
        Range(2538, 2552); // Kupo of Fortune, Unclouded (MIN/BTN), Dauntless Treader (FSH), Force of Nature (auger)
        Range(2785, 2797); // Phase IV rankings, Skysteel tool orders
        Range(2807, 2817); // An Ode to ... (fourth phase)
        Range(2527, 2537); // The Height of ... (second phase submissions)
        Range(2648, 2658); // ... of a Feather (third phase submissions)
        s.Add(1404);       // Mapping the Realm: The Diadem
        s.Add(2890);       // Work Hard, Play Hard (Skyrise Celebration fêtes)
        return s;
    }

    /// <summary>Achievements that need clouded (umbral-weather) nodes or fish, by class.</summary>
    public static readonly IReadOnlyDictionary<JobGroup, uint[]> CloudedAchievements = new Dictionary<JobGroup, uint[]>
    {
        [JobGroup.Miner] = new uint[] { 2541, 2542, 2543 },    // With Mines Unclouded
        [JobGroup.Botanist] = new uint[] { 2544, 2545, 2546 }, // With Scythes Unclouded
        [JobGroup.Fisher] = new uint[] { 2547, 2548, 2549 },   // Dauntless Treader
    };

    /// <summary>Force of Nature I–III: fire the aetheromatic auger.</summary>
    public static readonly uint[] AugerAchievements = { 2550, 2551, 2552 };

    /// <summary>True when an unfinished, targeted achievement for this class needs clouded / umbral gathering.</summary>
    public bool WantsClouded(JobGroup g) =>
        CloudedAchievements.TryGetValue(g, out var ids) && Targeted.Any(a => !a.Complete && ids.Contains(a.Id));

    public bool WantsAuger => Targeted.Any(a => !a.Complete && AugerAchievements.Contains(a.Id));

    private const string OldDiadem = "Heavensward Diadem (exploratory missions). Removed in patch 5.x.";
    private const string Phase2 = "Second phase of the Ishgardian Restoration has ended.";
    private const string Phase3 = "Third phase of the Ishgardian Restoration has ended.";

    /// <summary>
    /// Achievements still in the game data that can't be earned anymore. Checked against the game files:
    /// "Mapping the Realm: The Diadem" points at map 276 (territory 512), the removed Heavensward Diadem.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, string> Unobtainable = BuildUnobtainable();

    /// <summary>
    /// Checked against the game files and the FFXIV wiki (consolegameswiki, "Unachievable achievements" and
    /// the Ishgardian Restoration page). Still earnable and NOT listed here: "The Height of ..." and
    /// "... of a Feather" (Grade 2/3 items can still be submitted) and "Mapping the Realm: The Diadem".
    /// </summary>
    private static Dictionary<uint, string> BuildUnobtainable()
    {
        var d = new Dictionary<uint, string>();
        for (uint i = 1419; i <= 1432; i++) d[i] = OldDiadem; // Foot/Hand/Head in the Clouds, Crown of Thorns
        for (uint i = 1734; i <= 1737; i++) d[i] = OldDiadem; // Have a Haillenarte
        for (uint i = 1743; i <= 1745; i++) d[i] = OldDiadem; // Crowning Achievement (Diadem FATEs)
        d[2487] = Phase2; d[2488] = Phase2;                     // Phase II rankings
        d[2712] = Phase3; d[2713] = Phase3;                     // Phase III rankings
        d[2785] = Phase4Ranking; d[2786] = Phase4Ranking;       // Phase IV rankings
        return d;
    }

    private const string Phase4Ranking = "The fourth-phase skybuilder rankings have ended.";

    /// <summary>Submission achievements for older restoration phases: (class, phase) per id.</summary>
    public static readonly IReadOnlyDictionary<uint, (JobGroup Group, uint Phase)> PhaseSubmissionAchievements =
        new Dictionary<uint, (JobGroup, uint)>
        {
            [2535] = (JobGroup.Miner, 2), [2536] = (JobGroup.Botanist, 2), [2537] = (JobGroup.Fisher, 2), // The Height of ...
            [2656] = (JobGroup.Miner, 3), [2657] = (JobGroup.Botanist, 3), [2658] = (JobGroup.Fisher, 3), // ... of a Feather
        };

    /// <summary>Older phases (2, 3) this class still has unfinished, targeted submission achievements for.</summary>
    public IEnumerable<uint> WantedOldPhases(JobGroup g) =>
        Targeted.Where(a => !a.Complete && PhaseSubmissionAchievements.TryGetValue(a.Id, out var p) && p.Group == g)
                .Select(a => PhaseSubmissionAchievements[a.Id].Phase)
                .Distinct();

    private readonly Configuration config;
    private readonly Queue<uint> progressQueue = new();
    private uint pendingProgressId;
    private DateTime pendingSince;
    private DateTime syncStarted;
    private int syncTotal;

    public List<AchievementEntry> All { get; private set; } = new();
    public bool ClientDataLoaded { get; private set; }
    public SyncState Sync { get; private set; } = SyncState.Idle;
    public DateTime? LastSynced { get; private set; }
    public int SyncDone => syncTotal - progressQueue.Count - (pendingProgressId != 0 ? 1 : 0);
    public int SyncTotal => syncTotal;
    public int RemovedFromTargets { get; private set; }

    public AchievementCatalog(Configuration config)
    {
        this.config = config;
        Scan();
    }

    // ---------------- Game data ----------------

    public void Scan()
    {
        var sheet = Svc.Data.GetExcelSheet<Achievement>();
        var list = new List<AchievementEntry>();
        foreach (var row in sheet)
        {
            var name = row.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name)) continue;

            var desc = row.Description.ExtractText();
            var cat = row.AchievementCategory.ValueNullable?.Name.ExtractText() ?? "";
            var match = config.ExtraAchievements.Contains(row.RowId)
                        || KnownIds.Contains(row.RowId)
                        || MatchWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)
                                               || desc.Contains(w, StringComparison.OrdinalIgnoreCase)
                                               || cat.Contains(w, StringComparison.OrdinalIgnoreCase));
            if (!match) continue;
            if (Unobtainable.ContainsKey(row.RowId)) continue; // not shown at all

            var e = new AchievementEntry
            {
                Id = row.RowId,
                Name = name,
                Description = desc,
                Category = cat,
                Icon = (uint)row.Icon,
                Points = row.Points,
                Type = row.Type,
                Group = Classify(cat, name + " " + desc),
            };
            list.Add(e);
        }

        All = list.OrderBy(a => a.Group).ThenBy(a => a.Id).ToList();
        PruneTargets();
        Svc.Log.Info($"Found {All.Count} Diadem-related achievements.");
        RefreshCompletion();
    }

    /// <summary>Drop targets that no longer exist in the game data or can't be earned anymore.</summary>
    private void PruneTargets()
    {
        var valid = All.Select(a => a.Id).ToHashSet();
        var removed = config.TargetedAchievements.RemoveWhere(id => !valid.Contains(id));
        if (removed > 0)
        {
            RemovedFromTargets = removed;
            Svc.Log.Info($"Removed {removed} unobtainable or missing achievements from targets.");
            config.Save();
        }
    }

    private static JobGroup Classify(string category, string text)
    {
        // The game's own category is the most reliable ("Crafting & Gathering > Miner" etc.).
        if (category.Equals("Miner", StringComparison.OrdinalIgnoreCase)) return JobGroup.Miner;
        if (category.Equals("Botanist", StringComparison.OrdinalIgnoreCase)) return JobGroup.Botanist;
        if (category.Equals("Fisher", StringComparison.OrdinalIgnoreCase)) return JobGroup.Fisher;
        if (Jobs.CrafterNames.Any(c => category.Equals(c, StringComparison.OrdinalIgnoreCase))) return JobGroup.Crafters;

        foreach (var (group, words) in Jobs.Keywords)
            if (words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)))
                return group;
        return JobGroup.General;
    }

    // ---------------- Queries ----------------

    public IEnumerable<AchievementEntry> In(JobGroup g) =>
        All.Where(a => a.Group == g && !config.HiddenAchievements.Contains(a.Id));

    public IEnumerable<AchievementEntry> Visible => All.Where(a => !config.HiddenAchievements.Contains(a.Id));

    public IEnumerable<AchievementEntry> Targeted =>
        All.Where(a => config.TargetedAchievements.Contains(a.Id));

    public int RemainingFor(JobGroup g) => Targeted.Count(a => a.Group == g && !a.Complete);

    public int RemainingTotal => Targeted.Count(a => !a.Complete);

    // ---------------- Character data ----------------

    /// <summary>
    /// Pulls everything from the character: asks the server for the completed-achievement list, then the
    /// progress counter of every unfinished, obtainable achievement in the list.
    /// </summary>
    public unsafe void SyncFromCharacter()
    {
        var ach = GameAchievement.Instance();
        if (ach == null || Svc.Objects.LocalPlayer == null) return;

        syncStarted = DateTime.Now;
        if (!ach->IsLoaded())
        {
            ach->RequestCompletedAchievements();
            Sync = SyncState.LoadingCompletion;
        }
        else
        {
            RefreshCompletion();
            StartProgressRequests(onlyTargeted: false);
        }
    }

    /// <summary>Reads completion bits for the whole list. Cheap; no server request.</summary>
    public unsafe void RefreshCompletion()
    {
        var ach = GameAchievement.Instance();
        ClientDataLoaded = ach != null && ach->IsLoaded();
        if (!ClientDataLoaded) return;

        foreach (var a in All)
            a.Complete = ach->IsComplete((int)a.Id);

        if (!config.FirstScanDone)
        {
            if (config.AutoTargetAllIncomplete)
                foreach (var a in All.Where(a => !a.Complete))
                    config.TargetedAchievements.Add(a.Id);
            config.FirstScanDone = true;
            config.Save();
        }
    }

    /// <summary>Queue server progress requests. During a run only the targets are refreshed.</summary>
    public void StartProgressRequests(bool onlyTargeted)
    {
        progressQueue.Clear();
        pendingProgressId = 0;
        var source = onlyTargeted ? Targeted : Visible;
        foreach (var a in source.Where(a => !a.Complete))
            progressQueue.Enqueue(a.Id);
        syncTotal = progressQueue.Count;
        Sync = syncTotal > 0 ? SyncState.LoadingProgress : SyncState.Idle;
        if (Sync == SyncState.Idle) LastSynced = DateTime.Now;
    }

    /// <summary>Call every frame. Drives the sync steps one request at a time.</summary>
    public unsafe void Update()
    {
        var ach = GameAchievement.Instance();
        if (ach == null) return;

        if (!ClientDataLoaded && ach->IsLoaded())
            RefreshCompletion();

        switch (Sync)
        {
            case SyncState.LoadingCompletion:
                if (ach->IsLoaded())
                {
                    RefreshCompletion();
                    StartProgressRequests(onlyTargeted: false);
                }
                else if ((DateTime.Now - syncStarted).TotalSeconds > 10)
                {
                    Sync = SyncState.Idle;
                    Svc.Chat.PrintError("[Diadem Explorer] The server didn't send achievement data. Try again, or open the Achievements window once.");
                }
                return;

            case SyncState.LoadingProgress:
                UpdateProgressQueue(ach);
                return;
        }
    }

    private unsafe void UpdateProgressQueue(GameAchievement* ach)
    {
        if (pendingProgressId != 0)
        {
            // The client fills ProgressCurrent/ProgressMax for the requested id once the server answers.
            if (ach->ProgressAchievementId == pendingProgressId && ach->ProgressRequestState == GameAchievement.AchievementState.Loaded)
            {
                var e = All.FirstOrDefault(x => x.Id == pendingProgressId);
                if (e != null)
                {
                    e.ProgressCurrent = ach->ProgressCurrent;
                    e.ProgressMax = ach->ProgressMax;
                    if (e.ProgressMax > 0 && e.ProgressCurrent >= e.ProgressMax) e.Complete = true;
                }
                pendingProgressId = 0;
            }
            else if ((DateTime.Now - pendingSince).TotalSeconds > 3)
            {
                pendingProgressId = 0; // no answer, move on
            }
            return;
        }

        if (progressQueue.Count > 0)
        {
            pendingProgressId = progressQueue.Dequeue();
            pendingSince = DateTime.Now;
            ach->RequestAchievementProgress(pendingProgressId);
            return;
        }

        Sync = SyncState.Idle;
        LastSynced = DateTime.Now;
    }
}
