using System.Security.Cryptography;
using System.Text;

namespace ScallyWaagh.Core;

/// <summary>A game found on disk. Discovery never implies its settings can be edited.</summary>
public sealed record GameInstallation(
    string Id,
    string Name,
    string InstallPath,
    string Source,
    string? ExecutablePath = null,
    string? CoverImagePath = null,
    string? ExternalId = null,
    string? Version = null)
{
    public static string MakeId(string source, string installPath)
    {
        var norm = NormalizePath(installPath);
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(norm));
        return $"{source.ToLowerInvariant().Replace(' ', '-')}-{Convert.ToHexString(hash)[..10].ToLowerInvariant()}";
    }

    public static string NormalizePath(string path)
    {
        try { path = Path.GetFullPath(path); } catch { /* keep as is */ }
        return path.TrimEnd('\\', '/').ToLowerInvariant();
    }
}

/// <summary>Support levels from PRD FR-02A, shown independently of running state.</summary>
public enum SupportStatus
{
    Discovered,
    ConfigLocated,
    AutoOptimizationSupported,
    ManualGuidanceOnly
}

public static class SupportStatusText
{
    public static string Label(SupportStatus s) => s switch
    {
        SupportStatus.AutoOptimizationSupported => "Auto-optimization supported",
        SupportStatus.ConfigLocated => "Config located",
        SupportStatus.ManualGuidanceOnly => "Manual guidance only",
        _ => "Discovered"
    };
}

public sealed record DiscoveryContext(
    IReadOnlyList<string> ExtraScanFolders,
    IReadOnlyList<GameInstallation> ManualGames,
    bool ScanDefaultGameFolders = true);

public interface IGameDiscoveryProvider
{
    string Name { get; }
    IEnumerable<GameInstallation> Discover(DiscoveryContext context);
}

public interface IProcessMonitor
{
    /// <summary>True when any process of this game is running. Errors count as "running" (fail closed).</summary>
    bool IsRunning(GameInstallation game, IReadOnlyList<string> knownProcessNames);
}
