using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DiademExplorer.Data;

namespace DiademExplorer.Ipc;

/// <summary>
/// Reads GatherBuddy Reborn's saved settings (read-only) to catch setups that make it leave the Diadem
/// right away: no enabled auto-gather list, non-Diadem items on the list, or clouded-node resets.
/// </summary>
internal static class GbrPreflight
{
    public sealed record Result(List<string> Errors, List<string> Warnings)
    {
        public bool Ok => Errors.Count == 0;
    }

    /// <param name="checkLists">False when Diadem Explorer hands GatherBuddy its targets itself.</param>
    public static Result Check(bool checkLists = true, bool wantsAuger = false, bool wantsClouded = false)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var configRoot = Svc.PluginInterface.ConfigDirectory.Parent;
        if (configRoot == null) return new Result(errors, warnings);

        // Auto-gather lists
        var listsFile = checkLists ? FindFile(configRoot, "GatherbuddyReborn", "auto_gather_lists.json") : null;
        if (listsFile != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(listsFile));
                var enabledItems = new List<uint>();
                var enabledLists = new List<string>();
                foreach (var list in doc.RootElement.EnumerateArray())
                {
                    if (!list.TryGetProperty("Enabled", out var en) || !en.GetBoolean()) continue;
                    var name = list.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                    var items = list.TryGetProperty("EnabledItems", out var ei)
                        ? ei.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.True)
                            .Select(p => uint.TryParse(p.Name, out var id) ? id : 0).Where(id => id != 0).ToList()
                        : new List<uint>();
                    if (items.Count == 0) continue;
                    enabledLists.Add(string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name);
                    enabledItems.AddRange(items);
                }

                if (enabledItems.Count == 0)
                {
                    errors.Add("GatherBuddy has no enabled auto-gather list with items, so it would leave the Diadem at once. "
                               + "In GatherBuddy > Auto-Gather, add Grade 4 Skybuilders' materials to a list and tick it as enabled.");
                }
                else
                {
                    var diadem = Inspection.Entries.Select(e => e.RawItemId).ToHashSet();
                    var outside = enabledItems.Where(id => !diadem.Contains(id)).Distinct().ToList();
                    if (outside.Count > 0)
                        warnings.Add($"{outside.Count} item(s) on your enabled GatherBuddy list(s) ({string.Join(", ", enabledLists)}) "
                                     + "aren't Diadem materials. GatherBuddy leaves the Diadem to go get them.");
                }
            }
            catch (Exception e)
            {
                Svc.Log.Warning(e, "Couldn't read GatherBuddy's auto-gather lists");
            }
        }

        // Clouded node resets
        var mainFile = FindFile(configRoot, null, "GatherBuddyReborn.json");
        if (mainFile != null)
        {
            try
            {
                var text = File.ReadAllText(mainFile);
                bool On(string key) => text.Contains($"\"{key}\": true") || text.Contains($"\"{key}\":true");

                if (On("DiademFarmCloudedNodes") && !wantsClouded)
                    warnings.Add("GatherBuddy's \"Re-enter the Diadem to reset clouded nodes\" is on, but no \"Unclouded\" achievement is ticked, "
                                 + "so clouded nodes aren't on the list and the option won't do anything.");
                if (wantsAuger && !On("DiademAutoAetherCannon"))
                    warnings.Add("\"Force of Nature\" counts aetheromatic auger shots: turn on GatherBuddy's "
                                 + "\"Diadem auto-aethercannon\" so it fires the auger while gathering.");
            }
            catch (Exception e)
            {
                Svc.Log.Warning(e, "Couldn't read GatherBuddy's settings");
            }
        }

        return new Result(errors, warnings);
    }

    /// <summary>Plugin config folders differ in capitalisation between installs; match case-insensitively.</summary>
    private static string? FindFile(DirectoryInfo root, string? subfolder, string fileName)
    {
        var dir = root;
        if (subfolder != null)
        {
            dir = root.EnumerateDirectories().FirstOrDefault(d => d.Name.Equals(subfolder, StringComparison.OrdinalIgnoreCase));
            if (dir == null) return null;
        }
        return dir.EnumerateFiles().FirstOrDefault(f => f.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase))?.FullName;
    }
}
