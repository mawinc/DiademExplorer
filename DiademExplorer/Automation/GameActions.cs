using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace DiademExplorer.Automation;

/// <summary>Direct game interactions: menus, NPCs, gearsets, inventory.</summary>
internal static unsafe class GameActions
{
    /// <summary>Skybuilders' Scrip.</summary>
    public const uint SkybuildersScripId = 28063;

    public static uint CurrentJob => Svc.Objects.LocalPlayer?.ClassJob.RowId ?? 0;

    public static bool PlayerReady =>
        Svc.Objects.LocalPlayer != null
        && !Svc.Condition[ConditionFlag.BetweenAreas]
        && !Svc.Condition[ConditionFlag.BetweenAreas51]
        && !Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent]
        && !Svc.Condition[ConditionFlag.WatchingCutscene];

    public static bool Busy =>
        Svc.Condition[ConditionFlag.Gathering]
        || Svc.Condition[ConditionFlag.ExecutingGatheringAction]
        || Svc.Condition[ConditionFlag.Fishing]
        || Svc.Condition[ConditionFlag.Casting]
        || Svc.Condition[ConditionFlag.OccupiedInQuestEvent]
        || Svc.Condition[ConditionFlag.OccupiedInEvent];

    public static bool InDuty => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56];

    public static bool QueuedOrPopped =>
        Svc.Condition[ConditionFlag.WaitingForDutyFinder] || Svc.Condition[ConditionFlag.WaitingForDuty];

    public static int FreeInventorySlots => (int)InventoryManager.Instance()->GetEmptySlotsInBag();

    /// <summary>NQ count in the bags only (no armoury/equipped search): Diadem items and scrips live in the bags.</summary>
    public static int ItemCount(uint itemId) => InventoryManager.Instance()->GetInventoryItemCount(itemId, false, false, false);

    // ---------- Addons ----------

    public static AtkUnitBase* Addon(string name)
    {
        var a = RaptureAtkUnitManager.Instance()->GetAddonByName(name);
        return a != null && a->IsVisible && a->IsReady ? a : null;
    }

    public static bool IsOpen(string name) => Addon(name) != null;

    /// <summary>Fires an addon callback with int values, same as clicking a menu line or button.</summary>
    public static bool Callback(string addonName, bool close, params int[] values)
    {
        var addon = Addon(addonName);
        if (addon == null) return false;
        var atk = stackalloc AtkValue[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            atk[i].Type = AtkValueType.Int;
            atk[i].Int = values[i];
        }
        addon->FireCallback((uint)values.Length, atk, close);
        return true;
    }

    public static bool SelectString(int index) => Callback("SelectString", true, index);

    private static readonly string[] DialogAddons =
        { "Talk", "SelectString", "SelectIconString", "SelectYesno", "HWDGathererInspection", "HWDSupply", "ContentsFinderConfirm" };

    // Windows that are always around and only add noise to the log.
    private static readonly HashSet<string> CommonAddons = new(StringComparer.OrdinalIgnoreCase)
    {
        "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04", "_ActionBar05", "_ActionBar06",
        "_ActionBar07", "_ActionBar08", "_ActionBar09", "_ActionBarEx", "_ActionCross", "_ActionDoubleCrossL",
        "_ActionDoubleCrossR", "_ParameterWidget", "_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2",
        "_StatusCustom3", "_Exp", "_Money", "_NaviMap", "_MainCommand", "_ChatLogPanel_0", "_ChatLogPanel_1",
        "_ChatLogPanel_2", "_ChatLogPanel_3", "ChatLog", "ChatLogPanel_0", "_DTR", "_TargetInfo", "_TargetInfoMainTarget",
        "_TargetInfoBuffDebuff", "_TargetInfoCastBar", "_FocusTargetInfo", "_PartyList", "_ToDoList", "_BagWidget",
        "_TargetCursor", "_EnemyList", "_LimitBreak", "_CastBar", "_AreaText", "_WideText", "_PopUpText", "_FlyText",
        "_MiniTalk", "_Image", "_Image3", "NamePlate", "_ScreenText", "_TextError", "_Notification", "_NotificationIcMb",
        "_NotificationParty", "_AllianceList1", "_AllianceList2", "_TargetCursorGround", "_ContentGauge", "_StatusCustom4",
    };

    /// <summary>Every visible game window except the always-on HUD, for finding a window's real name.</summary>
    public static string VisibleAddons()
    {
        var names = new List<string>();
        var mgr = RaptureAtkUnitManager.Instance();
        if (mgr == null) return "";
        var list = mgr->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count && i < list.Entries.Length; i++)
        {
            var unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible) continue;
            var name = unit->NameString;
            if (string.IsNullOrEmpty(name) || CommonAddons.Contains(name)) continue;
            names.Add(name);
        }
        return string.Join(", ", names.Distinct());
    }

    /// <summary>Which dialog windows are open and which "busy" conditions are set — for the log.</summary>
    public static string DialogSnapshot()
    {
        var open = DialogAddons.Where(IsOpen).ToList();
        var flags = new List<string>();
        if (Svc.Condition[ConditionFlag.OccupiedInEvent]) flags.Add("InEvent");
        if (Svc.Condition[ConditionFlag.OccupiedInQuestEvent]) flags.Add("InQuestEvent");
        if (Svc.Condition[ConditionFlag.Casting]) flags.Add("Casting");
        if (Svc.Condition[ConditionFlag.Gathering]) flags.Add("Gathering");
        var target = Svc.Targets.Target?.Name.TextValue ?? "none";
        return $"Open: [{string.Join(", ", open)}] Busy: [{string.Join(", ", flags)}] Target: {target} Visible windows: [{VisibleAddons()}]";
    }
    public static bool SelectYes() => Callback("SelectYesno", true, 0);

    /// <summary>
    /// Advances an NPC's dialogue line ("Talk" window). The dialogue box has no agent of its own (lines come from
    /// the NPC's event script), so this sends it the same event a click on the speech bubble produces.
    /// </summary>
    public static bool AdvanceTalk()
    {
        var addon = Addon("Talk");
        if (addon == null) return false;
        var stage = AtkStage.Instance();
        var evt = new AtkEvent
        {
            Listener = (AtkEventListener*)addon,
            Target = stage != null ? &stage->AtkEventTarget : null,
        };
        var data = new AtkEventData();
        addon->ReceiveEvent(AtkEventType.MouseClick, 0, &evt, &data);
        return true;
    }
    public static bool CommenceDuty() => Callback("ContentsFinderConfirm", true, 8);

    // ---------- World ----------

    public static IGameObject? FindNpc(string name) =>
        Svc.Objects.Where(o => o.IsTargetable && o.Name.TextValue.Equals(name, StringComparison.OrdinalIgnoreCase))
                   .OrderBy(o => DistanceTo(o))
                   .FirstOrDefault();

    public static float DistanceTo(IGameObject o) =>
        Svc.Objects.LocalPlayer is { } me ? System.Numerics.Vector3.Distance(me.Position, o.Position) : float.MaxValue;

    public static void Interact(IGameObject o)
    {
        Svc.Targets.Target = o;
        // No line-of-sight check: otherwise the game refuses when the camera faces away from the NPC.
        // We only interact within talking range (4y), so this is what a player standing there could do.
        TargetSystem.Instance()->InteractWithObject((GameObjectStruct*)o.Address, false);
    }

    // ---------- Gearsets ----------

    /// <summary>Equips the given 1-based gearset, or the first gearset for the job when number is 0.</summary>
    public static bool EquipGearsetFor(uint classJob, int gearsetNumber)
    {
        var gs = RaptureGearsetModule.Instance();
        if (gearsetNumber > 0)
            return gs->EquipGearset(gearsetNumber - 1) == 0;

        for (var i = 0; i < 100; i++)
        {
            var e = gs->GetGearset(i);
            if (e == null || !e->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists)) continue;
            if (e->ClassJob == classJob)
                return gs->EquipGearset(i) == 0;
        }
        return false;
    }

    // ---------- Chat ----------

    /// <summary>Runs a slash command as if typed in chat. Only used for plugin commands like /gbr.</summary>
    public static void SendChatCommand(string command)
    {
        if (!command.StartsWith('/')) return;
        var bytes = Encoding.UTF8.GetBytes(command);
        if (bytes.Length > 500) return;
        var str = Utf8String.FromString(command);
        UIModule.Instance()->ProcessChatBoxEntry(str);
        str->Dtor(true);
    }
}
