using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace DiademExplorer.Ipc;

/// <summary>Small wrapper so a missing or outdated plugin never throws into the run loop.</summary>
internal static class IpcSafe
{
    public static T Call<T>(Func<T> f, T fallback)
    {
        try { return f(); }
        catch { return fallback; }
    }

    public static bool Do(Action a)
    {
        try { a(); return true; }
        catch (Exception e) { Svc.Log.Verbose($"IPC call failed: {e.Message}"); return false; }
    }

    public static bool PluginLoaded(string internalName) =>
        Svc.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded
            && (p.InternalName.Equals(internalName, StringComparison.OrdinalIgnoreCase)
                || p.Name.Equals(internalName, StringComparison.OrdinalIgnoreCase)));
}

/// <summary>vnavmesh: pathing to the entry NPC in the Firmament.</summary>
internal static class VNavmesh
{
    public static bool Loaded => IpcSafe.PluginLoaded("vnavmesh");

    public static bool IsReady() => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc(), false);

    public static bool PathfindAndMoveTo(Vector3 dest, bool fly) => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo").InvokeFunc(dest, fly), false);

    public static bool IsRunning() => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc()
              || Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.PathfindInProgress").InvokeFunc(), false);

    public static void Stop() => IpcSafe.Do(
        () => Svc.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction());
}

/// <summary>
/// GatherBuddy Reborn: does the actual gathering (and fishing, through AutoHook) inside the Diadem.
/// The Diadem items to gather are set up in GBR's own auto-gather list.
/// </summary>
internal static class GatherBuddyReborn
{
    // Internal name is "GatherBuddyReborn" (capital B). Also accept a live IPC answer, in case it's renamed again.
    public static bool Loaded => IpcSafe.PluginLoaded("GatherBuddyReborn")
        || IpcSafe.Call(() => Svc.PluginInterface.GetIpcSubscriber<int>("GatherBuddyReborn.Version").InvokeFunc() > 0, false);

    public static bool IsAutoGatherEnabled() => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<bool>("GatherBuddyReborn.IsAutoGatherEnabled").InvokeFunc(), false);

    /// <summary>True when GBR has nothing to do right now (e.g. waiting for a node window).</summary>
    public static bool IsAutoGatherWaiting() => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<bool>("GatherBuddyReborn.IsAutoGatherWaiting").InvokeFunc(), false);

    /// <summary>GBR's own status line (e.g. "Idle...", "Inventory is full").</summary>
    public static string StatusText() => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<string>("GatherBuddyReborn.GetAutoGatherStatusText").InvokeFunc() ?? "", "");

    // ---- Automation API (GatherBuddy's supported interface for other plugins) ----

    private static readonly Dictionary<uint, (bool Can, DateTime At)> canGatherCache = new();
    private static readonly Queue<uint> canGatherQueue = new();
    private static readonly HashSet<uint> canGatherQueued = new();
    private const int CanGatherChecksPerFrame = 4;

    /// <summary>
    /// Whether GatherBuddy knows how to gather this item (live check in game). Never asks GatherBuddy on the
    /// spot: unknown or stale items are queued and checked a few per frame by <see cref="UpdateCanGather"/>,
    /// so a page full of items can't freeze a frame. Until an item has been checked it counts as gatherable,
    /// so nothing is dropped by mistake (GatherBuddy still rejects anything it can't do when a run starts).
    /// </summary>
    public static bool CanGather(uint itemId)
    {
        var known = canGatherCache.TryGetValue(itemId, out var hit);
        if ((!known || (DateTime.Now - hit.At).TotalMinutes >= 10) && canGatherQueued.Add(itemId))
            canGatherQueue.Enqueue(itemId);
        return !known || hit.Can;
    }

    /// <summary>Call every frame: answers a few queued CanGather checks.</summary>
    public static void UpdateCanGather()
    {
        for (var i = 0; i < CanGatherChecksPerFrame && canGatherQueue.Count > 0; i++)
        {
            var itemId = canGatherQueue.Dequeue();
            canGatherQueued.Remove(itemId);
            var can = IpcSafe.Call(
                () => Svc.PluginInterface.GetIpcSubscriber<uint, bool>("GatherBuddyReborn.AutoGather.CanGather").InvokeFunc(itemId),
                true);
            canGatherCache[itemId] = (can, DateTime.Now);
        }
    }

    /// <summary>
    /// Starts a gather run for exactly these items. GBR makes a temporary "[IPC]" list, turns the user's own lists
    /// off for the run (exclusive) and restores them when the run ends. Returns (ok, message).
    /// </summary>
    public static (bool Ok, string Message) StartRun(string name, IEnumerable<(uint ItemId, uint Quantity)> items)
    {
        var request = JsonSerializer.Serialize(new
        {
            name,
            exclusive = true,
            countRetainers = false,
            items = items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity }).ToArray(),
        });
        var reply = IpcSafe.Call(
            () => Svc.PluginInterface.GetIpcSubscriber<string, string>("GatherBuddyReborn.AutoGather.StartList").InvokeFunc(request), "");
        if (string.IsNullOrEmpty(reply)) return (false, "GatherBuddy didn't answer (is it up to date?)");
        try
        {
            using var doc = JsonDocument.Parse(reply);
            var root = doc.RootElement;
            var ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
            var rejected = root.TryGetProperty("rejected", out var rej) && rej.ValueKind == JsonValueKind.Array ? rej.GetArrayLength() : 0;
            if (!ok)
                return (false, root.TryGetProperty("error", out var err) ? err.GetString() ?? "unknown error" : "unknown error");
            return (true, rejected > 0 ? $"{rejected} item(s) GatherBuddy can't gather were left out" : "");
        }
        catch (Exception e)
        {
            return (false, $"Unreadable reply from GatherBuddy: {e.Message}");
        }
    }

    /// <summary>Stops a run started with <see cref="StartRun"/>; GBR restores the user's lists.</summary>
    public static void StopRun() => IpcSafe.Do(
        () => Svc.PluginInterface.GetIpcSubscriber<bool>("GatherBuddyReborn.AutoGather.Stop").InvokeFunc());

    /// <summary>Item count of a list made through the API, or -1 if there's no such list.</summary>
    public static int ListCount(string listName) => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<string, int>("GatherBuddyReborn.Crafting.GetListCount").InvokeFunc(listName), -1);

    /// <summary>Deletes a list that was made through the API (GBR refuses to delete the user's own lists).</summary>
    public static bool DeleteList(string listName) => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<string, bool>("GatherBuddyReborn.Crafting.DeleteList").InvokeFunc(listName), false);

    /// <summary>Adds an item to a list made through the API, creating the list if needed. Returns the list's item count.</summary>
    public static int AddToList(string listName, uint itemId, uint quantity) => IpcSafe.Call(
        () => Svc.PluginInterface.GetIpcSubscriber<string, uint, uint, int>("GatherBuddyReborn.Crafting.AddItemToList").InvokeFunc(listName, itemId, quantity), 0);

    public static void SetAutoGatherEnabled(bool on)
    {
        var ok = IpcSafe.Do(() =>
            Svc.PluginInterface.GetIpcSubscriber<bool, object>("GatherBuddyReborn.SetAutoGatherEnabled").InvokeAction(on));
        if (!ok) Automation.GameActions.SendChatCommand(on ? "/gbr auto on" : "/gbr auto off");
    }
}

/// <summary>AutoHook: optional preset switch for Fisher.</summary>
internal static class AutoHook
{
    public static bool Loaded => IpcSafe.PluginLoaded("AutoHook");

    public static void SetPluginState(bool on) => IpcSafe.Do(
        () => Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoHook.SetPluginState").InvokeAction(on));

    public static void SetPreset(string name) => IpcSafe.Do(
        () => Svc.PluginInterface.GetIpcSubscriber<string, object>("AutoHook.SetPreset").InvokeAction(name));
}
