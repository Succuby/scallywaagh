using ScallyWaagh.Core;

namespace ScallyWaagh.Windows;

/// <summary>Local audit trail of every cleanup request and result (PRD 19, 20).</summary>
public sealed class CleanupLog(AppPaths paths)
{
    readonly object _gate = new();
    string File => Path.Combine(paths.Root, "cleanup-log.json");

    public List<CleanupAction> Load()
    {
        lock (_gate) { try { return Json.Read<List<CleanupAction>>(File) ?? []; } catch { return []; } }
    }

    public void Add(IEnumerable<CleanupAction> actions)
    {
        lock (_gate)
        {
            var all = Load();
            all.AddRange(actions);
            Json.WriteAtomic(File, all.OrderByDescending(a => a.At).Take(2000).ToList());
        }
    }

    public void Clear() { lock (_gate) { try { System.IO.File.Delete(File); } catch { } } }
}

/// <summary>Runs the automatic Gaming Session Cleanup. Does nothing unless the user switched it on.</summary>
public sealed class CleanupRunner(BackgroundAppService apps, CleanupLog log)
{
    /// <summary>Closed apps of the current session, for optional relaunch after the game.</summary>
    public List<(CleanupAction Action, string Path)> LastClosed { get; } = [];

    public CleanupSummary? RunForGame(GameInstallation game, IReadOnlyList<GameInstallation> allGames, CleanupSettings settings)
    {
        if (!settings.AutomaticEnabled) return null;
        var views = apps.Scan(allGames, 300);
        var actions = new List<CleanupAction>();
        LastClosed.Clear();
        foreach (var v in views.Where(v => v.Category is ProcessCategory.OptionalBackground or ProcessCategory.UserApplication))
        {
            var (eligible, reason) = CleanupPolicy.AutomaticEligibility(v, settings, game.Id);
            if (!eligible)
            {
                // Only log skips that are interesting to the user: allowlisted/approved apps or apps with a window.
                if (v.AllowlistId is not null || CleanupPolicy.IsApproved(v, settings)) actions.Add(new(DateTimeOffset.Now, game.Name, v.Name, "skipped", reason));
                continue;
            }
            var a = apps.CloseGracefully(v, game.Name);
            actions.Add(a);
            if (a.Result == "closed" && v.Path is not null) LastClosed.Add((a, v.Path));
        }
        var protectedCount = views.Count(v => v.Category is ProcessCategory.Protected or ProcessCategory.GameDependency && v.HasWindow);
        if (protectedCount > 0)
            actions.Add(new(DateTimeOffset.Now, game.Name, $"{protectedCount} protected or game-related app(s)", "skipped", "Never closed: Windows, security, launchers, drivers and anti-cheat."));
        log.Add(actions);
        Log.Info($"Cleanup for {game.Name}: {actions.Count(a => a.Result == "closed")} closed");
        return new CleanupSummary(actions);
    }

    public IReadOnlyList<CleanupAction> RelaunchClosed(string? gameName)
    {
        var results = LastClosed.Select(c => BackgroundAppService.Relaunch(c.Action with { GameName = gameName }, c.Path)).ToList();
        LastClosed.Clear();
        log.Add(results);
        return results;
    }
}
