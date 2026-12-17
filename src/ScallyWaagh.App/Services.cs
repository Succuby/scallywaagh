using ScallyWaagh.Changes;
using ScallyWaagh.Core;
using ScallyWaagh.Discovery;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

namespace ScallyWaagh.App;

/// <summary>Composition root: every dependency behind an interface or a small class so tests can swap them.</summary>
public sealed class Services
{
    public AppPaths Paths { get; } = new();
    public AppStateStore StateStore { get; }
    public AppState State { get; }
    public ISystemProbe SystemProbe { get; } = new WindowsSystemProbe();
    public IWindowsGamingProbe WindowsProbe { get; } = new WindowsGamingProbe();
    public DiscoveryService Discovery { get; } = DiscoveryService.CreateDefault();
    public IAdapterRegistry Adapters { get; } = AdapterRegistry.CreateDefault();
    public IProcessMonitor Processes { get; } = new ProcessMonitor();
    public IRecommendationEngine Engine { get; } = new RuleBasedRecommendationEngine();
    public HistoryRepository History { get; }
    public ChangeService Changes { get; }
    public BackgroundAppService BackgroundApps { get; } = new();
    public CleanupLog CleanupLog { get; }
    public CleanupRunner Cleanup { get; }
    public SessionStore Sessions { get; }

    public Services()
    {
        Paths.Ensure();
        StateStore = new AppStateStore(Paths);
        State = StateStore.Load();
        History = new HistoryRepository(Paths);
        Changes = new ChangeService(Paths, History, Processes);
        CleanupLog = new CleanupLog(Paths);
        Cleanup = new CleanupRunner(BackgroundApps, CleanupLog);
        Sessions = new SessionStore(Paths);
        Sessions.Prune(State.Adaptive.RetentionDays);
    }

    public void Save()
    {
        try { StateStore.Save(State); }
        catch (Exception ex) { Log.Error("Saving state", ex); }
    }
}
