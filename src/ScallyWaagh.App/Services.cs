using ScallyWaagh.Changes;
using ScallyWaagh.Core;
using ScallyWaagh.Discovery;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

namespace ScallyWaagh.App;

/// <summary>Composition root: every dependency behind an interface so tests can swap them.</summary>
public sealed class Services
{
    public AppPaths Paths { get; } = new();
    public AppStateStore StateStore { get; }
    public AppState State { get; }
    public ISystemProbe SystemProbe { get; } = new WindowsSystemProbe();
    public DiscoveryService Discovery { get; } = DiscoveryService.CreateDefault();
    public IAdapterRegistry Adapters { get; } = AdapterRegistry.CreateDefault();
    public IProcessMonitor Processes { get; } = new ProcessMonitor();
    public IRecommendationEngine Engine { get; } = new RuleBasedRecommendationEngine();
    public HistoryRepository History { get; }
    public ChangeService Changes { get; }

    public Services()
    {
        Paths.Ensure();
        StateStore = new AppStateStore(Paths);
        State = StateStore.Load();
        History = new HistoryRepository(Paths);
        Changes = new ChangeService(Paths, History, Processes);
    }

    public void Save()
    {
        try { StateStore.Save(State); }
        catch (Exception ex) { Log.Error("Saving state", ex); }
    }
}
