using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace DiademExplorer.Windows;

/// <summary>
/// Frame timing for the plugin's windows. When a window takes longer than <see cref="ThresholdMs"/> to draw,
/// the time spent in each marked section goes to the log, to track down slow frames.
/// </summary>
internal sealed class Perf
{
    public const double ThresholdMs = 40;

    private readonly string window;
    private readonly List<(string Name, double Ms)> marks = new();
    private readonly Stopwatch frame = new();
    private readonly Stopwatch section = new();

    public Perf(string window) => this.window = window;

    public void Begin()
    {
        marks.Clear();
        frame.Restart();
        section.Restart();
    }

    /// <summary>Records the time since the previous mark under this name.</summary>
    public void Mark(string name)
    {
        marks.Add((name, section.Elapsed.TotalMilliseconds));
        section.Restart();
    }

    public void End()
    {
        var total = frame.Elapsed.TotalMilliseconds;
        if (total < ThresholdMs) return;
        Svc.Log.Information($"[Perf] {window} took {total:N1} ms: " +
                            string.Join(", ", marks.Where(m => m.Ms >= 1).Select(m => $"{m.Name} {m.Ms:N1}")));
    }
}
