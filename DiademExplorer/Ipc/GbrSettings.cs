using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DiademExplorer.Ipc;

/// <summary>
/// Reads and switches two of GatherBuddy Reborn's Diadem options that its API doesn't cover:
/// <list type="bullet">
/// <item><b>Diadem auto-aethercannon</b> (<c>DiademAutoAetherCannon</c>): fires the aetheromatic auger at nearby enemies
/// when the gauge is ready. Needed for "Force of Nature".</item>
/// <item><b>Diadem windmire jumps</b> (<c>DiademWindmireJumps</c>): uses windmires to jump between islands.</item>
/// </list>
/// Switching works on GatherBuddy's live settings (<c>GatherBuddy.GatherBuddy.Config.AutoGatherConfig</c>) and then calls
/// its own <c>Save()</c>, so the change applies at once and is kept. That isn't a supported API, so every step is
/// guarded: if GatherBuddy changes, this reports failure and the user switches the option in GatherBuddy instead.
/// </summary>
internal static class GbrSettings
{
    public const string AetherCannon = "DiademAutoAetherCannon";
    public const string WindmireJumps = "DiademWindmireJumps";

    public static string Label(string option) => option switch
    {
        AetherCannon => "Diadem auto-aethercannon",
        WindmireJumps => "Diadem windmire jumps",
        _ => option,
    };

    public const string WhereToFind = "GatherBuddy Reborn → Config → Auto-Gather";

    private static readonly System.Collections.Generic.Dictionary<string, (bool? Value, DateTime At)> cache = new();

    /// <summary>Current value: from GatherBuddy's live settings, else its saved file. Null when unknown. Cached 2 s.</summary>
    public static bool? Get(string option)
    {
        if (cache.TryGetValue(option, out var hit) && (DateTime.Now - hit.At).TotalSeconds < 2) return hit.Value;
        var value = GetUncached(option);
        cache[option] = (value, DateTime.Now);
        return value;
    }

    private static bool? GetUncached(string option)
    {
        if (LiveAutoGatherConfig() is { } cfg && cfg.GetType().GetProperty(option) is { } prop && prop.PropertyType == typeof(bool))
            return (bool)prop.GetValue(cfg)!;
        return FromFile(option);
    }

    /// <summary>Turns an option on in the running GatherBuddy and saves it. Returns false if that isn't possible.</summary>
    public static bool TurnOn(string option)
    {
        try
        {
            var root = LiveConfig();
            var cfg = root?.GetType().GetProperty("AutoGatherConfig")?.GetValue(root);
            var prop = cfg?.GetType().GetProperty(option);
            if (root == null || cfg == null || prop == null || prop.PropertyType != typeof(bool) || !prop.CanWrite) return false;
            if ((bool)prop.GetValue(cfg)!) return true;

            prop.SetValue(cfg, true);
            cache.Remove(option);
            root.GetType().GetMethod("Save", Type.EmptyTypes)?.Invoke(root, null);
            Svc.Log.Information($"[GBR settings] Turned on \"{Label(option)}\" in GatherBuddy.");
            return true;
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, $"[GBR settings] Couldn't turn on {option}.");
            return false;
        }
    }

    // ---------------- GatherBuddy's live settings ----------------

    private static object? LiveConfig()
    {
        try
        {
            // GatherBuddy Reborn's assembly, loaded by Dalamud in its own load context; take the one with live settings.
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()
                                         .Where(a => a.GetName().Name == "GatherBuddyReborn")
                                         .Reverse())
            {
                var type = asm.GetType("GatherBuddy.GatherBuddy");
                var config = type?.GetProperty("Config", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (config != null) return config;
            }
        }
        catch (Exception e)
        {
            Svc.Log.Verbose($"[GBR settings] Live settings not reachable: {e.Message}");
        }
        return null;
    }

    private static object? LiveAutoGatherConfig()
    {
        var root = LiveConfig();
        return root?.GetType().GetProperty("AutoGatherConfig")?.GetValue(root);
    }

    // ---------------- Saved file fallback ----------------

    private static bool? FromFile(string option)
    {
        try
        {
            var dir = Svc.PluginInterface.ConfigDirectory.Parent;
            var file = dir?.EnumerateFiles().FirstOrDefault(f => f.Name.Equals("GatherBuddyReborn.json", StringComparison.OrdinalIgnoreCase));
            if (file == null) return null;
            var text = File.ReadAllText(file.FullName);
            if (text.Contains($"\"{option}\": true") || text.Contains($"\"{option}\":true")) return true;
            if (text.Contains($"\"{option}\": false") || text.Contains($"\"{option}\":false")) return false;
        }
        catch
        {
            // unknown
        }
        return null;
    }
}
