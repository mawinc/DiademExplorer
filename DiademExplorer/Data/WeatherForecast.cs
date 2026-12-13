using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace DiademExplorer.Data;

/// <summary>
/// Weather forecast for any zone, computed the way the game does: one weather every 8 Eorzean hours
/// (1,400 real seconds, the same moment in every zone), picked from the zone's weather table with the
/// game's seed calculation. The Diadem's table only lists Snow; its umbral weather is decided by the instance,
/// so there the change times are exact but the upcoming weathers can't be known.
/// </summary>
public static class WeatherForecast
{
    public const int PeriodSeconds = 1400;

    public sealed record Slot(DateTime Start, byte WeatherId, string Name, uint Icon, bool Known);

    private static long NowUnix => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Time until the next weather change (same moment in every zone).</summary>
    public static TimeSpan TimeLeft => TimeSpan.FromSeconds(PeriodSeconds - NowUnix % PeriodSeconds);

    /// <summary>True when the zone decides its own weather (the Diadem): only the change times are predictable.</summary>
    public static bool IsInstanceWeather(uint territory) => Rates(territory).Count <= 1;

    /// <summary>The next <paramref name="count"/> weather periods after the current one, with local start times.</summary>
    public static List<Slot> Next(uint territory, int count)
    {
        var slots = new List<Slot>();
        var periodStart = NowUnix - NowUnix % PeriodSeconds;
        var instance = IsInstanceWeather(territory);
        for (var i = 1; i <= count; i++)
        {
            var start = periodStart + (long)i * PeriodSeconds;
            var local = DateTimeOffset.FromUnixTimeSeconds(start).LocalDateTime;
            if (instance)
            {
                slots.Add(new Slot(local, 0, "decided by the instance", 0, false));
                continue;
            }
            var id = Pick(territory, start);
            var (name, icon) = Describe(id);
            slots.Add(new Slot(local, id, name, icon, true));
        }
        return slots;
    }

    // ---------------- Game formula ----------------

    /// <summary>The game's weather seed (0-99) for the period containing <paramref name="unixSeconds"/>.</summary>
    private static int Target(long unixSeconds)
    {
        var bell = unixSeconds / 175;                       // Eorzean hours
        var increment = (uint)((bell + 8 - bell % 8) % 24);
        var totalDays = (uint)(unixSeconds / 4200);         // Eorzean days
        var calcBase = totalDays * 100 + increment;
        var step1 = (calcBase << 11) ^ calcBase;
        var step2 = (step1 >> 8) ^ step1;
        return (int)(step2 % 100);
    }

    private static byte Pick(uint territory, long unixSeconds)
    {
        var target = Target(unixSeconds);
        var cumulative = 0;
        foreach (var (weather, rate) in Rates(territory))
        {
            cumulative += rate;
            if (target < cumulative) return weather;
        }
        return Rates(territory).LastOrDefault().Weather;
    }

    // ---------------- Data (cached) ----------------

    private static readonly Dictionary<uint, List<(byte Weather, int Rate)>> RateCache = new();
    private static readonly Dictionary<byte, (string Name, uint Icon)> WeatherCache = new();

    private static List<(byte Weather, int Rate)> Rates(uint territory)
    {
        if (RateCache.TryGetValue(territory, out var hit)) return hit;
        var list = new List<(byte, int)>();
        if (Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory) is { } tt
            && Svc.Data.GetExcelSheet<WeatherRate>().GetRowOrDefault(tt.WeatherRate.RowId) is { } wr)
        {
            for (var i = 0; i < wr.Weather.Count; i++)
                if (wr.Rate[i] > 0) list.Add(((byte)wr.Weather[i].RowId, wr.Rate[i]));
        }
        RateCache[territory] = list;
        return list;
    }

    public static (string Name, uint Icon) Describe(byte weatherId)
    {
        if (WeatherCache.TryGetValue(weatherId, out var hit)) return hit;
        var row = Svc.Data.GetExcelSheet<Weather>().GetRowOrDefault(weatherId);
        var result = row is { } w ? (w.Name.ExtractText(), (uint)w.Icon) : ("", 0u);
        WeatherCache[weatherId] = result;
        return result;
    }
}
