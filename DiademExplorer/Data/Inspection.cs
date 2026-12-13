using System.Collections.Generic;
using System.Linq;
using DiademExplorer.Automation;
using Lumina.Excel.Sheets;

namespace DiademExplorer.Data;

/// <summary>
/// One thing the Resource Inspector (Flotpassant) accepts: <see cref="Batch"/> raw Diadem items for one approved item,
/// paying <see cref="Scrips"/> Skybuilders' Scrips and <see cref="Points"/> restoration (ranking) points per batch.
/// </summary>
public sealed record InspectionEntry(
    uint RawItemId,
    string RawName,
    uint ApprovedItemId,
    string ApprovedName,
    int Batch,
    JobGroup Group,
    int Level,
    int Scrips,
    int Points,
    bool WeatherOnly,
    bool Artisanal,
    uint Phase)
{
    public double PointsPerItem => (double)Points / Batch;
    public double ScripsPerItem => (double)Scrips / Batch;
}

public sealed record PendingTurnIn(InspectionEntry Entry, int Have)
{
    public int Batches => Have / Entry.Batch;
}

/// <summary>Reads the HWDGathererInspection sheet: what the Firmament's Resource Inspector accepts and pays.</summary>
public static class Inspection
{
    public static IReadOnlyList<InspectionEntry> Entries { get; private set; } = new List<InspectionEntry>();

    // Umbral nodes are gathering point type 8; they only appear during umbral weather (checked in the game files).
    private const byte UmbralPointType = 8;

    public static void Load()
    {
        var items = Svc.Data.GetExcelSheet<Item>();
        var gathering = Svc.Data.GetExcelSheet<GatheringItem>();
        var fish = Svc.Data.GetExcelSheet<FishParameter>();
        var rewards = Svc.Data.GetExcelSheet<HWDGathererInspectionReward>();
        var points = Svc.Data.GetExcelSheet<GatheringPoint>();
        var sheet = Svc.Data.GetExcelSheet<HWDGathererInspection>();

        // GatheringItem -> the node types it grows on
        var nodeTypes = new Dictionary<uint, HashSet<byte>>();
        foreach (var row in Svc.Data.GetSubrowExcelSheet<GatheringItemPoint>())
            foreach (var sub in row)
                if (points.GetRowOrDefault(sub.GatheringPoint.RowId) is { } gp)
                {
                    if (!nodeTypes.TryGetValue(row.RowId, out var set)) nodeTypes[row.RowId] = set = new HashSet<byte>();
                    set.Add(gp.Type);
                }

        var all = new List<(InspectionEntry Entry, uint Phase)>();
        foreach (var row in sheet)
        {
            foreach (var d in row.HWDGathererInspectionData)
            {
                if (d.ItemReceived.RowId == 0 || d.AmountRequired == 0) continue;

                uint raw;
                int level;
                JobGroup group;
                var weatherOnly = false;
                if (d.FishParameter.RowId != 0)
                {
                    if (fish.GetRowOrDefault(d.FishParameter.RowId) is not { } f) continue;
                    raw = f.Item.RowId;
                    level = f.GatheringItemLevel.ValueNullable?.GatheringItemLevel ?? 0;
                    group = JobGroup.Fisher;
                }
                else
                {
                    if (gathering.GetRowOrDefault(d.RequiredItem.RowId) is not { } g) continue;
                    raw = g.Item.RowId;
                    level = g.GatheringItemLevel.ValueNullable?.GatheringItemLevel ?? 0;
                    group = GuessGroup(row.RowId);
                    weatherOnly = nodeTypes.TryGetValue(d.RequiredItem.RowId, out var types)
                                  && types.Count > 0 && types.All(t => t == UmbralPointType);
                }
                if (raw == 0) continue;

                // Two reward rows: during the phase and after it. Old grades (2, 3) now pay the second, much smaller one
                // (0 scrips, 0-3 points); for the current grade both rows are the same. So always use the last row.
                var reward = d.Reward.Count > 0 ? rewards.GetRowOrDefault(d.Reward[d.Reward.Count - 1].RowId) : null;
                var rawName = items.GetRowOrDefault(raw)?.Name.ExtractText() ?? raw.ToString();
                var appName = items.GetRowOrDefault(d.ItemReceived.RowId)?.Name.ExtractText() ?? d.ItemReceived.RowId.ToString();
                all.Add((new InspectionEntry(raw, rawName, d.ItemReceived.RowId, appName, d.AmountRequired, group, level,
                                             reward?.Scrips ?? 0, reward?.Points ?? 0, weatherOnly,
                                             rawName.Contains("Artisanal"), d.Phase.RowId), d.Phase.RowId));
            }
        }

        // All phases: Grade 2/3 items still count for "The Height of ..." and "... of a Feather".
        NewestPhase = all.Count == 0 ? 0 : all.Max(x => x.Phase);
        Entries = all.Where(x => x.Phase != 0)
                     .Select(x => x.Entry)
                     .GroupBy(e => e.RawItemId).Select(g => g.First())
                     .ToList();
        Svc.Log.Debug($"Resource Inspector accepts {Entries.Count} items (newest phase {NewestPhase}).");
    }

    /// <summary>The current restoration phase (Grade 4).</summary>
    public static uint NewestPhase { get; private set; }

    public static string GradeOf(uint phase) => $"Grade {phase}";

    // Sheet rows 1 and 2 hold the Miner and Botanist lists (checked against the game files); fish are row 3.
    private static JobGroup GuessGroup(uint row) => row switch
    {
        1 => JobGroup.Miner,
        2 => JobGroup.Botanist,
        _ => JobGroup.General,
    };

    /// <summary>Items in the bags with at least one full batch.</summary>
    private static List<PendingTurnIn> pendingCache = new();
    private static System.DateTime pendingAt = System.DateTime.MinValue;

    /// <summary>Items in the bags with at least one full batch. Cached for half a second.</summary>
    public static List<PendingTurnIn> Pending()
    {
        if ((System.DateTime.Now - pendingAt).TotalSeconds < 0.5) return pendingCache;
        pendingCache = PendingUncached();
        pendingAt = System.DateTime.Now;
        return pendingCache;
    }

    /// <summary>Fresh count, no cache: for turn-in decisions right after an inspection.</summary>
    public static List<PendingTurnIn> PendingNow() => PendingUncached();

    private static List<PendingTurnIn> PendingUncached() =>
        Entries.Select(e => new PendingTurnIn(e, GameActions.ItemCount(e.RawItemId)))
               .Where(p => p.Batches > 0)
               .ToList();
}
