using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface.Textures;
using DiademExplorer.Data;

namespace DiademExplorer.Windows;

/// <summary>
/// Looks up every game icon and data table the windows use a few at a time after the plugin loads, so the
/// first time a window opens doesn't pay ~100 first lookups in a single frame.
/// </summary>
internal sealed class Warmup
{
    private const int PerFrame = 4;
    private readonly Queue<uint> icons = new();
    private bool tablesDone;

    public Warmup(AchievementCatalog catalog)
    {
        var ids = new List<uint> { GameState.DiademBannerImage, GameState.SkybuildersScripIcon, GameState.AugerIcon };
        ids.AddRange(Jobs.Gatherers.Select(Jobs.IconOf));
        ids.Add(Jobs.IconOf(8));
        ids.AddRange(catalog.All.Select(a => a.Icon));
        foreach (var id in ids.Where(i => i != 0).Distinct()) icons.Enqueue(id);
    }

    public bool Done => tablesDone && icons.Count == 0;

    /// <summary>Call every frame until <see cref="Done"/>.</summary>
    public void Update()
    {
        if (!tablesDone)
        {
            // First-time table reads; item icons also fill GameState's cache.
            _ = GameState.Weather;
            _ = GatherFocus.LevelOf(Jobs.MIN);
            foreach (var e in Inspection.Entries)
            {
                var icon = GameState.ItemIcon(e.RawItemId);
                if (icon != 0) icons.Enqueue(icon);
            }
            tablesDone = true;
            return;
        }

        for (var i = 0; i < PerFrame && icons.Count > 0; i++)
            _ = Svc.Textures.GetFromGameIcon(new GameIconLookup(icons.Dequeue())).GetWrapOrEmpty();
    }
}
