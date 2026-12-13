using System;
using System.Collections.Generic;
using System.Linq;
using DiademExplorer.Ipc;
using Lumina.Excel.Sheets;
using PlayerStateStruct = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace DiademExplorer.Data;

public enum FocusMode
{
    /// <summary>Gather what your unfinished achievements need, favouring the most skyward points.</summary>
    BestValue,
    /// <summary>Every current (Grade 4) Diadem material the job can gather.</summary>
    Everything,
}

/// <summary>
/// Picks which Diadem materials GatherBuddy should go for, per job, from the targeted achievements:
/// <list type="bullet">
/// <item>Skyward score / "An Ode to ..." → the Grade 4 items worth the most points (13 per batch for MIN/BTN).</item>
/// <item>"With ... Unclouded" / "Dauntless Treader" → clouded (umbral-weather) nodes and fish.</item>
/// <item>"The Height of ..." / "... of a Feather" → Grade 2 / Grade 3 items, which can still be submitted.</item>
/// <item>Fisher → artisanal fish ("An Ode to Angling" counts only those) plus the best regular fish as filler.</item>
/// </list>
/// Every item is also checked live with GatherBuddy, so anything it can't gather in game is left out.
/// </summary>
public static class GatherFocus
{
    public static int LevelOf(uint classJob)
    {
        if (Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault(classJob) is not { } cj || cj.ExpArrayIndex < 0) return 0;
        unsafe
        {
            var ps = PlayerStateStruct.Instance();
            return ps == null ? 0 : ps->ClassJobLevels[cj.ExpArrayIndex];
        }
    }

    /// <summary>The items for this job under the configured focus.</summary>
    private static readonly Dictionary<(JobGroup, FocusMode, bool), (List<InspectionEntry> Items, DateTime At)> SelectCache = new();

    /// <summary>The items for this job under the configured focus. Cached for two seconds (the UI asks every frame).</summary>
    public static List<InspectionEntry> Select(JobGroup group, Configuration c, AchievementCatalog catalog)
    {
        var key = (group, c.Focus, c.IncludeWeatherOnly);
        if (SelectCache.TryGetValue(key, out var hit) && (DateTime.Now - hit.At).TotalSeconds < 2) return hit.Items;
        var items = SelectUncached(group, c, catalog);
        SelectCache[key] = (items, DateTime.Now);
        return items;
    }

    private static List<InspectionEntry> SelectUncached(JobGroup group, Configuration c, AchievementCatalog catalog)
    {
        var job = Jobs.JobOf(group) ?? 0;
        var level = LevelOf(job);
        var gatherable = Inspection.Entries
            .Where(e => e.Group == group && (level == 0 || e.Level <= level))
            .Where(e => GatherBuddyReborn.CanGather(e.RawItemId))
            .ToList();

        // Clouded (umbral) nodes when an "Unclouded" / "Dauntless Treader" achievement is targeted (or always, if set).
        // GatherBuddy handles them its own way, including its "reset clouded nodes" re-entry if that option is on.
        var wantsClouded = c.IncludeWeatherOnly || catalog.WantsClouded(group);
        var current = gatherable.Where(e => e.Phase == Inspection.NewestPhase && (wantsClouded || !e.WeatherOnly)).ToList();

        var picked = new List<InspectionEntry>();
        if (c.Focus == FocusMode.Everything)
            picked.AddRange(current);
        else
        {
            picked.AddRange(BestValue(group, current));
            if (wantsClouded) picked.AddRange(current.Where(e => e.WeatherOnly));
        }

        // Older phases for "The Height of ..." / "... of a Feather"
        foreach (var phase in catalog.WantedOldPhases(group))
            picked.AddRange(gatherable.Where(e => e.Phase == phase && (group != JobGroup.Fisher || e.Artisanal)));

        return picked.Distinct().ToList();
    }

    /// <summary>Highest skyward points per item; Fisher also always keeps every artisanal fish.</summary>
    private static IEnumerable<InspectionEntry> BestValue(JobGroup group, List<InspectionEntry> current)
    {
        var always = current.Where(e => !e.WeatherOnly).ToList();
        if (always.Count == 0) return current;

        if (group == JobGroup.Fisher)
        {
            var regular = always.Where(e => !e.Artisanal).ToList();
            var bestRegular = regular.Count == 0 ? Enumerable.Empty<InspectionEntry>()
                : regular.Where(e => e.PointsPerItem >= regular.Max(x => x.PointsPerItem));
            return current.Where(e => e.Artisanal).Concat(bestRegular);
        }

        var bestPoints = always.Max(e => e.PointsPerItem);
        return always.Where(e => e.PointsPerItem >= bestPoints);
    }

    /// <summary>Why each kind of item is in the selection, for the UI.</summary>
    public static string Reason(InspectionEntry e, JobGroup group, AchievementCatalog catalog)
    {
        if (e.Phase != Inspection.NewestPhase)
            return e.Phase == 2 ? "for \"The Height of ...\"" : "for \"... of a Feather\"";
        if (e.WeatherOnly) return "clouded node (\"Unclouded\" achievements)";
        if (group == JobGroup.Fisher && e.Artisanal) return "artisanal fish (\"An Ode to Angling\")";
        return "most skyward points";
    }

    /// <summary>One line for the UI, e.g. "10 items · Grade 4 · up to 13 pts per turn-in".</summary>
    public static string Describe(JobGroup group, Configuration c, AchievementCatalog catalog)
    {
        var items = Select(group, c, catalog);
        if (items.Count == 0) return "nothing gatherable at this level";
        var grades = string.Join("/", items.Select(e => e.Phase).Distinct().OrderBy(p => p));
        return $"{items.Count} items · Grade {grades} · up to {items.Max(e => e.Points)} pts / {items.Max(e => e.Scrips)} scrips per turn-in";
    }
}
