using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;

namespace DiademExplorer.Automation;

/// <summary>
/// Logs every event Flotpassant's Resource Control window receives (type + param), so a manual click on each
/// tab and button shows exactly what the game expects. Used to make the plugin's clicks match.
/// </summary>
internal sealed class EventRecorder : IDisposable
{
    public const string InspectorWindow = "HWDGathereInspect";

    public EventRecorder()
    {
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreReceiveEvent, InspectorWindow, OnEvent);
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreReceiveEvent, "Talk", OnEvent);
    }

    public void Dispose()
    {
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreReceiveEvent, InspectorWindow, OnEvent);
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreReceiveEvent, "Talk", OnEvent);
    }

    private static void OnEvent(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonReceiveEventArgs e) return;
        // Skip mouse move / over / out noise; keep clicks and everything else.
        var t = (int)e.AtkEventType;
        if (t is 5 or 6 or 7) return;
        Svc.Log.Information($"[Window event] {args.AddonName}: type={t} ({e.AtkEventType}) param={e.EventParam}");
    }
}
