using System;
using System.Collections.Generic;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DiademExplorer.Automation;

/// <summary>
/// Clicks game windows the way a player does: picks a list row, presses a button. Used where the window's
/// internal callback codes aren't known, so we don't have to guess them.
/// </summary>
internal static unsafe class UiClicker
{
    private const int ComponentNodeTypeStart = 1000;

    /// <summary>Every visible component of the given type in the addon, in node order.</summary>
    public static List<nint> Components(AtkUnitBase* addon, ComponentType type)
    {
        var found = new List<nint>();
        if (addon == null) return found;
        CollectComponents(&addon->UldManager, type, found, 0);
        return found;
    }

    private static void CollectComponents(AtkUldManager* uld, ComponentType type, List<nint> found, int depth)
    {
        if (depth > 4) return;
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || (ushort)node->Type < ComponentNodeTypeStart || !node->IsVisible()) continue;
            var comp = ((AtkComponentNode*)node)->Component;
            if (comp == null) continue;
            if (comp->GetComponentType() == type) found.Add((nint)comp);
            if (type != ComponentType.List) CollectComponents(&comp->UldManager, type, found, depth + 1);
        }
    }

    /// <summary>All text inside a component (button label, list row cells), joined with " | ".</summary>
    public static string TextOf(AtkComponentBase* comp)
    {
        if (comp == null) return "";
        var sb = new StringBuilder();
        AppendText(&comp->UldManager, sb, 0);
        return sb.ToString();
    }

    private static void AppendText(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        if (depth > 3) return;
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null) continue;
            if (node->Type == NodeType.Text)
            {
                var t = ((AtkTextNode*)node)->NodeText.ToString();
                if (!string.IsNullOrWhiteSpace(t))
                {
                    if (sb.Length > 0) sb.Append(" | ");
                    sb.Append(t.Trim());
                }
            }
            else if ((ushort)node->Type >= ComponentNodeTypeStart && ((AtkComponentNode*)node)->Component is var c && c != null)
            {
                AppendText(&c->UldManager, sb, depth + 1);
            }
        }
    }

    /// <summary>Sends a real button click to the addon that owns the button.</summary>
    public static bool Click(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (addon == null || button == null || !button->IsEnabled) return false;
        var owner = button->OwnerNode;
        if (owner == null) return false;
        var evtSource = owner->AtkResNode.AtkEventManager.Event;
        if (evtSource == null) return false;

        // Replay the button's own registered event (its real type and param), the way a mouse click arrives.
        var data = new AtkEventData();
        Svc.Log.Information($"[Click] '{TextOf((AtkComponentBase*)button)}' on {addon->NameString}: type={evtSource->State.EventType} param={evtSource->Param}");
        addon->ReceiveEvent(evtSource->State.EventType, (int)evtSource->Param, evtSource, &data);
        return true;
    }

    /// <summary>Selects a list row as if clicked.</summary>
    public static void Select(AtkComponentList* list, int index)
    {
        list->SelectItem(index, true);
        list->DispatchItemEvent(index, AtkEventType.ListItemClick);
    }

    /// <summary>Text of each row of a list.</summary>
    public static List<string> Rows(AtkComponentList* list)
    {
        var rows = new List<string>();
        var count = list->GetItemCount();
        for (var i = 0; i < count && i < 200; i++)
        {
            var r = list->GetItemRenderer(i);
            rows.Add(r == null ? "" : TextOf((AtkComponentBase*)r));
        }
        return rows;
    }

    // ---------------- Flotpassant's "Resource Control" window ----------------

    private static string? inspectorName;

    /// <summary>
    /// Finds the Resource Control window by its buttons ("Auto-submit" + "Request Inspection"), so it works
    /// whatever the window is called internally. Remembers the name once found.
    /// </summary>
    public static AtkUnitBase* FindInspector(Configuration c)
    {
        if (inspectorName != null)
        {
            var known = GameActions.Addon(inspectorName);
            if (known != null) return known;
        }

        var mgr = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if (mgr == null) return null;
        var list = mgr->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count && i < list.Entries.Length; i++)
        {
            var unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible || !unit->IsReady) continue;
            if (FindButton(unit, c.AutoSubmitText) == null || FindButton(unit, c.RequestInspectionText) == null) continue;
            if (inspectorName != unit->NameString)
            {
                inspectorName = unit->NameString;
                Svc.Log.Information($"[Turn-in] Resource Control window found: \"{inspectorName}\"");
            }
            return unit;
        }
        return null;
    }

    public static bool InspectorOpen(Configuration c) => FindInspector(c) != null;

    /// <summary>Job tab the Resource Control window is showing: value 1 (0 Miner, 1 Botanist, 2 Fisher); -1 if unknown.</summary>
    public static int CurrentTab(AtkUnitBase* addon) =>
        addon != null && addon->AtkValuesCount > 1 && addon->AtkValues[1].Type == AtkValueType.UInt
            ? (int)addon->AtkValues[1].UInt
            : -1;

    /// <summary>Selected job tab, its skyward score and the "Total x/y" line from the Resource Control window.</summary>
    public static (int Tab, uint Score, string Total)? ReadInspector(AtkUnitBase* addon)
    {
        if (addon == null || addon->AtkValuesCount < 5) return null;
        var v = addon->AtkValues;
        if (v[1].Type != AtkValueType.UInt || v[3].Type != AtkValueType.UInt) return null;
        var total = v[4].Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString
            ? v[4].String.ToString() ?? ""
            : "";
        return ((int)v[1].UInt, v[3].UInt, total);
    }

    public static string DumpInspector(Configuration c)
    {
        var a = FindInspector(c);
        return a == null ? "Resource Control window is not open." : DumpAddon(a);
    }

    /// <summary>First button whose text contains <paramref name="text"/> (case-insensitive).</summary>
    public static AtkComponentButton* FindButton(AtkUnitBase* addon, string text)
    {
        if (addon == null || string.IsNullOrWhiteSpace(text)) return null;
        foreach (var b in Components(addon, ComponentType.Button))
        {
            var btn = (AtkComponentButton*)b;
            if (TextOf((AtkComponentBase*)btn).Contains(text, StringComparison.OrdinalIgnoreCase)) return btn;
        }
        return null;
    }

    /// <summary>Readable dump of a window: values, buttons and list rows. For tuning the turn-in from the log.</summary>
    public static string Dump(string addonName)
    {
        var addon = GameActions.Addon(addonName);
        return addon == null ? $"{addonName} is not open." : DumpAddon(addon);
    }

    public static string DumpAddon(AtkUnitBase* addon)
    {
        var addonName = addon->NameString;
        var sb = new StringBuilder();
        sb.AppendLine($"== {addonName}: {addon->AtkValuesCount} values");
        for (var i = 0; i < addon->AtkValuesCount && i < 120; i++)
        {
            var v = addon->AtkValues[i];
            var s = v.Type switch
            {
                AtkValueType.Int => v.Int.ToString(),
                AtkValueType.UInt => v.UInt.ToString(),
                AtkValueType.Bool => v.Byte != 0 ? "true" : "false",
                AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString => v.String.ToString() ?? "",
                _ => "",
            };
            if (v.Type != 0) sb.AppendLine($"  [{i}] {v.Type}: {s}");
        }
        foreach (var b in Components(addon, ComponentType.Button))
        {
            var btn = (AtkComponentButton*)b;
            sb.AppendLine($"  button '{TextOf((AtkComponentBase*)btn)}' enabled={btn->IsEnabled}");
        }
        foreach (var l in Components(addon, ComponentType.List))
        {
            var list = (AtkComponentList*)l;
            sb.AppendLine($"  list: {list->GetItemCount()} rows, selected {list->SelectedItemIndex}");
            var rows = Rows(list);
            for (var i = 0; i < rows.Count; i++) sb.AppendLine($"    {i}: {rows[i]}");
        }
        return sb.ToString();
    }
}
