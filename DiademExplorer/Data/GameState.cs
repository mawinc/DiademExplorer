using System;
using System.Collections.Generic;
using DiademExplorer.Automation;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using Lumina.Excel.Sheets;

namespace DiademExplorer.Data;

/// <summary>
/// Things read straight from the game's memory instead of from windows: the duty timer, weather, scrips,
/// and leaving the duty.
/// </summary>
public static unsafe class GameState
{
    public const uint SkybuildersScripIcon = 65073;
    /// <summary>The Diadem's duty-finder banner image.</summary>
    public const uint DiademBannerImage = 112384;

    /// <summary>Umbral weather in the Ishgardian Restoration Diadem: Flare, Duststorms, Levin, Tempest.</summary>
    private static readonly HashSet<byte> UmbralWeather = new() { 133, 134, 135, 136 };

    /// <summary>Exact time left in the current duty, from the game's duty director. Null outside a timed duty.</summary>
    public static TimeSpan? InstanceTimeLeft
    {
        get
        {
            var ef = EventFramework.Instance();
            if (ef == null) return null;
            var director = ef->GetInstanceContentDirector();
            if (director == null) return null;
            var seconds = director->ContentTimeLeft;
            return seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
        }
    }

    public static byte WeatherId
    {
        get
        {
            var wm = WeatherManager.Instance();
            return wm == null ? (byte)0 : wm->GetCurrentWeather();
        }
    }

    public static bool IsUmbralWeather => UmbralWeather.Contains(WeatherId);

    public static (string Name, uint Icon) Weather
    {
        get
        {
            var id = WeatherId;
            if (id == 0) return ("", 0);
            var row = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Weather>().GetRowOrDefault(id);
            return row is { } w ? (w.Name.ExtractText(), (uint)w.Icon) : ("", 0);
        }
    }

    public static int Scrips => GameActions.ItemCount(GameActions.SkybuildersScripId);

    // ---------------- Aetheromatic auger (Diadem duty action) ----------------

    /// <summary>Duty action "Aetheromatic Auger": 25y range, 3s cast. Charges fill like a limit break gauge.</summary>
    public const uint AugerActionId = 19700;
    public const uint AugerIcon = 61271;

    /// <summary>Current / max auger charges, read from the duty action manager. Null when the auger isn't available.</summary>
    public static (int Current, int Max)? AugerCharges
    {
        get
        {
            var dam = DutyActionManager.GetInstanceIfReady();
            if (dam == null || !dam->ActionsPresent) return null;
            for (var i = 0; i < dam->NumValidSlots && i < dam->ActionId.Length; i++)
                if (dam->ActionId[i] == AugerActionId)
                    return (dam->CurCharges[i], dam->MaxCharges[i]);
            return null;
        }
    }

    public static bool CanLeaveDuty => GameActions.InDuty && EventFramework.CanLeaveCurrentContent();

    /// <summary>Leaves the current duty directly, without the duty menu.</summary>
    public static void LeaveDuty()
    {
        if (CanLeaveDuty) EventFramework.LeaveCurrentContent(false);
    }

    // ---------------- Item icons ----------------

    private static readonly Dictionary<uint, uint> ItemIcons = new();

    public static uint ItemIcon(uint itemId)
    {
        if (ItemIcons.TryGetValue(itemId, out var icon)) return icon;
        icon = Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.Icon ?? 0;
        ItemIcons[itemId] = icon;
        return icon;
    }
}
