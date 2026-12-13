using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Lumina.Excel.Sheets;

namespace DiademExplorer.Data;

/// <summary>
/// Finds where an NPC stands from the game data, so we can walk to them before they're loaded in the object table.
/// </summary>
public static class NpcLocator
{
    private static readonly Dictionary<(string, uint), Vector3?> Cache = new();

    public static Vector3? Find(string npcName, uint territory)
    {
        var key = (npcName.ToLowerInvariant(), territory);
        if (Cache.TryGetValue(key, out var hit)) return hit;

        Vector3? result = null;
        try
        {
            var ids = Svc.Data.GetExcelSheet<ENpcResident>()
                .Where(n => n.Singular.ExtractText().Equals(npcName, StringComparison.OrdinalIgnoreCase))
                .Select(n => n.RowId)
                .ToHashSet();

            if (ids.Count > 0)
            {
                var level = Svc.Data.GetExcelSheet<Level>()
                    .FirstOrDefault(l => ids.Contains(l.Object.RowId) && l.Territory.RowId == territory);
                if (level.RowId != 0)
                    result = new Vector3(level.X, level.Y, level.Z);
            }
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, $"Couldn't look up {npcName}");
        }

        Cache[key] = result;
        return result;
    }
}
