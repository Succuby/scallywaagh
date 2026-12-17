namespace ScallyWaagh.Core;

/// <summary>PRD Section 19 categories. Unknown always means "no action".</summary>
public enum ProcessCategory { Protected, GameDependency, UserApplication, OptionalBackground, Unknown }

public enum CleanupMode { ObserveOnly, AskBeforeClosing, RememberApprovedApps }

public sealed record ProcessView(
    int Pid,
    string Name,
    string? Path,
    string? Publisher,
    ProcessCategory Category,
    string Reason,
    double? CpuPercent,
    long? RamBytes,
    double? GpuPercent,
    bool HasWindow,
    string? AllowlistId,
    IReadOnlyList<string> Warnings,
    DateTimeOffset SampledAt)
{
    public string CategoryText => Category switch
    {
        ProcessCategory.Protected => "Protected system / security",
        ProcessCategory.GameDependency => "Game, launcher or driver",
        ProcessCategory.UserApplication => "Your application",
        ProcessCategory.OptionalBackground => "Optional background app",
        _ => "Unknown (left alone)"
    };
}

/// <summary>
/// One entry of the built-in, versioned allowlist (PRD Section 20). Matched by the package folder in
/// C:\Program Files\WindowsApps (which Windows protects), never by a loose process-name substring.
/// </summary>
public sealed record AllowlistEntry(string Id, string Name, string PackagePrefix, string Publisher, string Description);

public static class BloatwareAllowlist
{
    public const string Version = "2026.12.1";

    public static readonly IReadOnlyList<AllowlistEntry> Entries =
    [
        new("copilot", "Microsoft Copilot (app)", "Microsoft.Copilot_", "Microsoft", "The Copilot app window. Edge, WebView2, Microsoft 365 and Windows Search are never touched."),
        new("bing-news", "Microsoft News", "Microsoft.BingNews_", "Microsoft", "News reader app."),
        new("bing-weather", "Microsoft Weather", "Microsoft.BingWeather_", "Microsoft", "Weather app."),
        new("clipchamp", "Clipchamp", "Clipchamp.Clipchamp_", "Microsoft", "Video editor. Skipped automatically if it does not close (for example while exporting)."),
        new("get-help", "Get Help", "Microsoft.GetHelp_", "Microsoft", "Windows support app."),
        new("tips", "Tips / Get Started", "Microsoft.Getstarted_", "Microsoft", "Windows tips app."),
        new("solitaire", "Microsoft Solitaire Collection", "Microsoft.MicrosoftSolitaireCollection_", "Microsoft", "Card games."),
        new("store", "Microsoft Store (window)", "Microsoft.WindowsStore_", "Microsoft", "Store window only; downloads in progress keep it open."),
        new("calculator", "Calculator", "Microsoft.WindowsCalculator_", "Microsoft", "Calculator app."),
        new("maps", "Maps", "Microsoft.WindowsMaps_", "Microsoft", "Maps app."),
        new("feedback", "Feedback Hub", "Microsoft.WindowsFeedbackHub_", "Microsoft", "Feedback app."),
    ];

    public static AllowlistEntry? Match(string? path)
    {
        if (path is null) return null;
        var marker = @"\WindowsApps\";
        var i = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0 || !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase)) return null;
        var package = path[(i + marker.Length)..];
        return Entries.FirstOrDefault(e => package.StartsWith(e.PackagePrefix, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record ApprovedApp(string ExePath, string Name, string? Publisher);

public sealed class CleanupSettings
{
    /// <summary>Off until the user opts in (PRD Section 20).</summary>
    public bool AutomaticEnabled { get; set; }
    public CleanupMode Mode { get; set; } = CleanupMode.ObserveOnly;
    public HashSet<string> DisabledAllowlistIds { get; set; } = [];
    public List<ApprovedApp> ApprovedApps { get; set; } = [];
    /// <summary>Executable names (without .exe) the user wants kept open, always.</summary>
    public HashSet<string> PinnedApps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>gameId -> executable names to keep open for that game.</summary>
    public Dictionary<string, HashSet<string>> PerGameKeep { get; set; } = [];
    public bool RelaunchAfterGame { get; set; }
}

public sealed record CleanupAction(DateTimeOffset At, string? GameName, string App, string Result, string Reason, long? RamBefore = null);

public sealed record CleanupSummary(IReadOnlyList<CleanupAction> Actions)
{
    public int Closed => Actions.Count(a => a.Result == "closed");
    public int Skipped => Actions.Count(a => a.Result != "closed");
    public string Text => $"Closed {Closed} optional app{(Closed == 1 ? "" : "s")}; skipped {Skipped} protected/active app{(Skipped == 1 ? "" : "s")}.";
}

/// <summary>Pure rules: who may be closed. No process is touched here.</summary>
public static class CleanupPolicy
{
    public static bool IsPinned(ProcessView p, CleanupSettings s, string? gameId) =>
        s.PinnedApps.Contains(p.Name) || (gameId is not null && s.PerGameKeep.TryGetValue(gameId, out var keep) && keep.Contains(p.Name));

    public static bool IsApproved(ProcessView p, CleanupSettings s) =>
        p.Path is not null && s.ApprovedApps.Any(a => string.Equals(a.ExePath, p.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Candidates for the automatic run: allowlisted (and not opted out) or explicitly approved apps. Never protected, never unknown.</summary>
    public static (bool Eligible, string Reason) AutomaticEligibility(ProcessView p, CleanupSettings s, string? gameId)
    {
        if (p.Category is ProcessCategory.Protected or ProcessCategory.GameDependency or ProcessCategory.Unknown)
            return (false, p.Reason);
        if (IsPinned(p, s, gameId)) return (false, "Pinned by you: kept open.");
        if (!p.HasWindow) return (false, "No window to close gracefully, so it is left running.");
        if (p.Category == ProcessCategory.OptionalBackground && p.AllowlistId is not null)
            return s.DisabledAllowlistIds.Contains(p.AllowlistId) ? (false, "You opted this app out of cleanup.") : (true, "On the built-in optional-apps list.");
        if (s.Mode == CleanupMode.RememberApprovedApps && IsApproved(p, s)) return (true, "You approved closing this app before games.");
        return (false, "Not approved for automatic closing.");
    }

    /// <summary>Can the user close it by hand from the Background Apps page (Ask Before Closing)?</summary>
    public static bool ManualEligible(ProcessView p) =>
        p.HasWindow && p.Category is ProcessCategory.UserApplication or ProcessCategory.OptionalBackground;
}
