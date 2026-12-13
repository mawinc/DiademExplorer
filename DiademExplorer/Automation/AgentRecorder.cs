using System;
using System.Linq;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DiademExplorer.Automation;

/// <summary>
/// Logs every event the Resource Inspector's agent (the game code behind Flotpassant's window) receives:
/// event kind + values. Pressing Auto-submit, Request Inspection or a job tab ends up here, so one turn-in
/// shows the exact messages; the plugin can then send them to the agent directly instead of clicking buttons.
/// </summary>
internal sealed unsafe class AgentRecorder : IDisposable
{
    /// <summary>Agent for Flotpassant's "Resource Control" window.</summary>
    public const AgentId InspectionAgent = AgentId.HwdGathererInspection;

    private delegate AtkValue* ReceiveEventDelegate(AgentInterface* agent, AtkValue* returnValue, AtkValue* values, uint valueCount, ulong eventKind);

    private Hook<ReceiveEventDelegate>? hook;

    public AgentRecorder()
    {
        try
        {
            var agent = AgentModule.Instance()->GetAgentByInternalId(InspectionAgent);
            if (agent == null || agent->VirtualTable == null)
            {
                Svc.Log.Warning("[Agent] Resource Inspector agent not found; not recording.");
                return;
            }
            // This agent type's own ReceiveEvent: hooking it only sees events for this window.
            var address = (nint)agent->VirtualTable->ReceiveEvent;
            hook = Svc.Hooking.HookFromAddress<ReceiveEventDelegate>(address, Detour);
            hook.Enable();
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "[Agent] Couldn't hook the Resource Inspector agent.");
        }
    }

    public void Dispose() => hook?.Dispose();

    private AtkValue* Detour(AgentInterface* agent, AtkValue* returnValue, AtkValue* values, uint valueCount, ulong eventKind)
    {
        try
        {
            Svc.Log.Information($"[Agent event] HwdGathererInspection kind={eventKind} values=[{Describe(values, valueCount)}]");
        }
        catch
        {
            // never break the game's own handling
        }
        return hook!.Original(agent, returnValue, values, valueCount, eventKind);
    }

    public static string Describe(AtkValue* values, uint count)
    {
        if (values == null) return "";
        var sb = new StringBuilder();
        for (var i = 0; i < count && i < 32; i++)
        {
            var v = values[i];
            if (i > 0) sb.Append(", ");
            sb.Append(v.Type switch
            {
                AtkValueType.Int => $"int {v.Int}",
                AtkValueType.UInt => $"uint {v.UInt}",
                AtkValueType.Bool => $"bool {v.Byte != 0}",
                AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString => $"str \"{v.String}\"",
                _ => $"{v.Type}",
            });
        }
        return sb.ToString();
    }
}
