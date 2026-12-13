using System.Collections.Generic;
using System.Linq;
using DiademExplorer.Data;

namespace DiademExplorer.Ipc;

/// <summary>
/// Creates one GatherBuddy auto-gather list per gatherer with every Diadem material that class can gather,
/// through GatherBuddy's own API, so they show up in its Auto-Gather tab.
/// </summary>
internal static class GbrDiademLists
{
    public static readonly JobGroup[] Groups = { JobGroup.Miner, JobGroup.Botanist, JobGroup.Fisher };

    public static string ListName(JobGroup g) => $"Diadem - {g}";

    /// <summary>Every Diadem material for a class, as (item, quantity) pairs. Used for the GatherBuddy lists.</summary>
    public static List<(uint ItemId, uint Quantity)> ItemsFor(JobGroup g, uint quantity) =>
        Inspection.Entries.Where(e => e.Group == g && e.Phase == Inspection.NewestPhase)
                          .Select(e => (e.RawItemId, quantity))
                          .ToList();

    /// <summary>The focused selection for a run (see <see cref="GatherFocus"/>).</summary>
    public static List<(uint ItemId, uint Quantity)> FocusedItemsFor(JobGroup g, Configuration c, AchievementCatalog catalog) =>
        GatherFocus.Select(g, c, catalog)
                   .Select(e => (e.RawItemId, (uint)System.Math.Max(1, c.GbrTargetQuantity)))
                   .ToList();

    public static bool AllExist() => Groups.All(g => GatherBuddyReborn.ListCount(ListName(g)) > 0);

    /// <summary>(Re)creates the three lists. Returns a one-line summary for chat / the settings window.</summary>
    public static string CreateOrRefresh(uint quantity)
    {
        if (!GatherBuddyReborn.Loaded) return "GatherBuddy Reborn isn't loaded.";

        var parts = new List<string>();
        foreach (var g in Groups)
        {
            var name = ListName(g);
            if (GatherBuddyReborn.ListCount(name) >= 0) GatherBuddyReborn.DeleteList(name); // rebuild cleanly

            var count = 0;
            foreach (var (item, qty) in ItemsFor(g, quantity))
                count = System.Math.Max(count, GatherBuddyReborn.AddToList(name, item, qty));

            var wanted = ItemsFor(g, quantity).Count;
            parts.Add(count == wanted ? $"{g} {count}" : $"{g} {count}/{wanted}");
        }

        var summary = $"GatherBuddy lists ready: {string.Join(", ", parts)} items.";
        Svc.Log.Information($"[GBR lists] {summary}");
        return summary;
    }
}
