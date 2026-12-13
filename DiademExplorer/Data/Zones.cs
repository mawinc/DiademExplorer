using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace DiademExplorer.Data;

public static class Zones
{
    /// <summary>Foundation's Firmament (where the Diadem entry NPC stands).</summary>
    public const uint DefaultFirmament = 886;

    /// <summary>Territory ids whose place name is "The Diadem", found at load. Covers old and current versions.</summary>
    public static HashSet<uint> DiademTerritories { get; private set; } = new();

    public static void Load()
    {
        var sheet = Svc.Data.GetExcelSheet<TerritoryType>();
        // Intended use 47 = the Ishgardian Restoration Diadem. The Heavensward versions (512, 514, 515, 624,
        // 625, 656) are still in the data but can't be entered anymore.
        DiademTerritories = sheet
            .Where(t => t.TerritoryIntendedUse.RowId == 47)
            .Select(t => t.RowId)
            .ToHashSet();

        // Checked against the game files; also covers a future change to the intended-use id.
        DiademTerritories.UnionWith(new uint[] { 901, 929, 939 });
        Svc.Log.Debug($"Diadem territories: {string.Join(", ", DiademTerritories)}");
    }

    public static uint Current => Svc.ClientState.TerritoryType;

    public static bool InDiadem(Configuration c) =>
        c.DiademTerritoryOverride != 0 ? Current == c.DiademTerritoryOverride : DiademTerritories.Contains(Current);

    public static bool InFirmament(Configuration c) =>
        Current == (c.FirmamentTerritoryOverride != 0 ? c.FirmamentTerritoryOverride : DefaultFirmament);

    public static string NameOf(uint territory) =>
        Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory) is { } t
            ? t.PlaceName.ValueNullable?.Name.ExtractText() ?? territory.ToString()
            : territory.ToString();
}
