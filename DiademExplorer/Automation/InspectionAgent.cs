using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DiademExplorer.Automation;

/// <summary>
/// Talks to the Resource Inspector's agent (the game code behind Flotpassant's window) directly, sending the same
/// events the window's buttons send, so nothing on screen is clicked. Event kind 1, recorded from the game:
/// <list type="bullet">
/// <item><c>[14, tab]</c> switch job tab (0 Miner, 1 Botanist, 2 Fisher)</item>
/// <item><c>[12]</c> Auto-submit (fill the five slots)</item>
/// <item><c>[11]</c> Request Inspection</item>
/// <item><c>[-2]</c> close (sent by the window itself)</item>
/// </list>
/// The agent only accepts these while the inspection session is open, i.e. after talking to Flotpassant.
/// </summary>
internal static unsafe class InspectionAgent
{
    private const ulong EventKind = 1;
    private const int SelectTabEvent = 14;
    private const int AutoSubmitEvent = 12;
    private const int RequestInspectionEvent = 11;

    private static AgentInterface* Agent
    {
        get
        {
            var module = AgentModule.Instance();
            return module == null ? null : module->GetAgentByInternalId(AgentRecorder.InspectionAgent);
        }
    }

    /// <summary>True while the inspection session is open and the agent can take events.</summary>
    public static bool Ready => Agent is var a && a != null && a->IsAgentActive();

    public static bool SelectTab(int tab) => Send(SelectTabEvent, (uint)tab);
    public static bool AutoSubmit() => Send(AutoSubmitEvent);
    public static bool RequestInspection() => Send(RequestInspectionEvent);

    private static bool Send(int command, uint? arg = null)
    {
        var agent = Agent;
        if (agent == null || !agent->IsAgentActive()) return false;

        var count = arg.HasValue ? 2u : 1u;
        var values = stackalloc AtkValue[2];
        values[0].Type = AtkValueType.Int;
        values[0].Int = command;
        if (arg.HasValue)
        {
            values[1].Type = AtkValueType.UInt;
            values[1].UInt = arg.Value;
        }
        var result = new AtkValue();
        agent->ReceiveEvent(&result, values, count, EventKind);
        return true;
    }
}
