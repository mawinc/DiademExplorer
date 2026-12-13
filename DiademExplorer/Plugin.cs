using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DiademExplorer.Automation;
using DiademExplorer.Data;
using DiademExplorer.Ipc;
using DiademExplorer.Windows;

namespace DiademExplorer;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/diadem";
    private const string ShortCommand = "/dex";

    public Configuration Config { get; }
    public AchievementCatalog Catalog { get; }
    public DiademRunner Runner { get; }

    public readonly WindowSystem Windows = new("DiademExplorer");
    public MainWindow MainWindow { get; }
    public SettingsWindow SettingsWindow { get; }
    private readonly OverlayWindow overlay;
    private readonly EventRecorder eventRecorder;
    private readonly Warmup warmup;
    private readonly AgentRecorder agentRecorder;

    public Plugin(IDalamudPluginInterface pi)
    {
        Svc.Init(pi);
        Config = pi.GetPluginConfig() as Configuration ?? new Configuration();
        foreach (var job in Jobs.Gatherers) Config.Jobs.TryAdd(job, new JobSettings());

        Zones.Load();
        Inspection.Load();
        Catalog = new AchievementCatalog(Config);
        Runner = new DiademRunner(Config, Catalog);
        eventRecorder = new EventRecorder();
        warmup = new Warmup(Catalog);
        agentRecorder = new AgentRecorder();

        MainWindow = new MainWindow(this);
        SettingsWindow = new SettingsWindow(this);
        overlay = new OverlayWindow(this);
        Windows.AddWindow(MainWindow);
        Windows.AddWindow(SettingsWindow);
        Windows.AddWindow(overlay);

        var help = new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Diadem Explorer. Subcommands: start, stop, turnin, settings.",
        };
        Svc.Commands.AddHandler(Command, help);
        Svc.Commands.AddHandler(ShortCommand, new CommandInfo(OnCommand) { ShowInHelp = false });

        pi.UiBuilder.Draw += Windows.Draw;
        pi.UiBuilder.OpenMainUi += MainWindow.Toggle;
        pi.UiBuilder.OpenConfigUi += SettingsWindow.Toggle;
        Svc.Framework.Update += OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        GatherBuddyReborn.UpdateCanGather();
        if (!warmup.Done) warmup.Update();
        Catalog.Update();
        Runner.Update();
    }

    private void OnCommand(string cmd, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "start": Runner.Start(); break;
            case "stop": Runner.Stop(); break;
            case "turnin": Runner.TurnInNow(); break;
            case "settings" or "config": SettingsWindow.Toggle(); break;
            default: MainWindow.Toggle(); break;
        }
    }

    public void Dispose()
    {
        Runner.Stop();
        Svc.Framework.Update -= OnUpdate;
        Svc.PluginInterface.UiBuilder.Draw -= Windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= MainWindow.Toggle;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= SettingsWindow.Toggle;
        Svc.Commands.RemoveHandler(Command);
        Svc.Commands.RemoveHandler(ShortCommand);
        Windows.RemoveAllWindows();
        Runner.Dispose();
        eventRecorder.Dispose();
        agentRecorder.Dispose();
    }
}
