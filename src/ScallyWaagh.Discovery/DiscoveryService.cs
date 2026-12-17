using ScallyWaagh.Core;

namespace ScallyWaagh.Discovery;

public sealed record DiscoveryResult(IReadOnlyList<GameInstallation> Games, IReadOnlyList<string> Warnings, DateTimeOffset ScannedAt);

public sealed class DiscoveryService(IEnumerable<IGameDiscoveryProvider> providers)
{
    public static DiscoveryService CreateDefault() => new(
    [
        new SteamProvider(), new BattleNetProvider(), new EpicProvider(), new GogProvider(), new UbisoftProvider(), new FirestormProvider(),
        new UninstallRegistryProvider(), new XboxProvider(), new FolderScanProvider(), new ManualProvider()
    ]);

    /// <summary>Runs every provider in isolation; one broken launcher never hides the others. Duplicates are merged by install path.</summary>
    public DiscoveryResult Discover(DiscoveryContext context)
    {
        var warnings = new List<string>();
        var byPath = new Dictionary<string, GameInstallation>();
        foreach (var provider in providers)
        {
            try
            {
                foreach (var g in provider.Discover(context))
                {
                    var key = GameInstallation.NormalizePath(g.InstallPath);
                    // A path inside an already-known game (or containing it) is the same install.
                    var existing = byPath.Keys.FirstOrDefault(k => key == k || key.StartsWith(k + "\\") || k.StartsWith(key + "\\"));
                    if (existing is null) byPath[key] = g;
                    else if (byPath[existing].CoverImagePath is null && g.CoverImagePath is not null)
                        byPath[existing] = byPath[existing] with { CoverImagePath = g.CoverImagePath };
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"{provider.Name}: could not be read ({ex.Message}).");
                Log.Error($"Discovery provider {provider.Name}", ex);
            }
        }
        var games = byPath.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new DiscoveryResult(games, warnings, DateTimeOffset.Now);
    }
}
