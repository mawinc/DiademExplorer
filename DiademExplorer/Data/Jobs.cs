using System.Collections.Generic;

namespace DiademExplorer.Data;

/// <summary>Achievement groups shown as tabs. Gatherers can be automated; the rest are tracked only.</summary>
public enum JobGroup
{
    General,
    Miner,
    Botanist,
    Fisher,
    Crafters,
}

public static class Jobs
{
    public const uint MIN = 16;
    public const uint BTN = 17;
    public const uint FSH = 18;

    public static readonly uint[] Gatherers = { MIN, BTN, FSH };

    public static readonly Dictionary<uint, string> Abbrev = new()
    {
        [8] = "CRP", [9] = "BSM", [10] = "ARM", [11] = "GSM", [12] = "LTW", [13] = "WVR", [14] = "ALC", [15] = "CUL",
        [MIN] = "MIN", [BTN] = "BTN", [FSH] = "FSH",
    };

    public static readonly string[] CrafterNames =
        { "Carpenter", "Blacksmith", "Armorer", "Goldsmith", "Leatherworker", "Weaver", "Alchemist", "Culinarian" };

    /// <summary>Game icon of a class/job (the round job icon set starts at 62100).</summary>
    public static uint IconOf(uint classJob) => 62100 + classJob;

    /// <summary>Icon used for a tab / card. Crafters use Carpenter, General uses the Diadem duty icon.</summary>
    public static uint IconOf(JobGroup g) => g switch
    {
        JobGroup.Miner => IconOf(MIN),
        JobGroup.Botanist => IconOf(BTN),
        JobGroup.Fisher => IconOf(FSH),
        JobGroup.Crafters => IconOf(8),
        _ => 0,
    };

    public static JobGroup? GroupOf(uint classJob) => classJob switch
    {
        MIN => JobGroup.Miner,
        BTN => JobGroup.Botanist,
        FSH => JobGroup.Fisher,
        >= 8 and <= 15 => JobGroup.Crafters,
        _ => null,
    };

    public static uint? JobOf(JobGroup g) => g switch
    {
        JobGroup.Miner => MIN,
        JobGroup.Botanist => BTN,
        JobGroup.Fisher => FSH,
        _ => null,
    };

    // Keywords used to sort achievements into a tab. English client text; other languages land in General.
    public static readonly (JobGroup Group, string[] Words)[] Keywords =
    {
        (JobGroup.Miner, new[] { "miner", "mining", "quarry", "quarried", "mined", "pickaxe" }),
        (JobGroup.Botanist, new[] { "botanist", "logging", "harvest", "logged", "hatchet" }),
        (JobGroup.Fisher, new[] { "fisher", "fishing", "angler", "caught", "spearfish" }),
        (JobGroup.Crafters, new[] { "carpenter", "blacksmith", "armorer", "goldsmith", "leatherworker", "weaver",
                                    "alchemist", "culinarian", "crafted", "craft", "saw", "hammer", "round knife",
                                    "needle", "alembic", "frypan" }),
    };
}
