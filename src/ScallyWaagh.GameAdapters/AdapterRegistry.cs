using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

public sealed class AdapterRegistry(IEnumerable<IGameAdapter> adapters) : IAdapterRegistry
{
    public static AdapterRegistry CreateDefault() => new([new SatisfactoryAdapter(), new ValheimAdapter()]);

    public IReadOnlyList<IGameAdapter> All { get; } = adapters.ToList();

    /// <summary>Fixed adapters first; adapters that depend on the install folder (World of Warcraft editions) are created per game.</summary>
    public IGameAdapter? Resolve(GameInstallation game) =>
        All.FirstOrDefault(a => a.Matches(game)) ?? (WowAdapter.IsWow(game) ? new WowAdapter(game) : null);
}

/// <summary>Read-only hints for games without a verified adapter: where their settings probably live. Never used to write.</summary>
public static class ConfigLocator
{
    public sealed record ConfigHint(string Engine, string Location);

    public static ConfigHint? Find(GameInstallation game)
    {
        try { return Wtf(game) ?? Unreal(game) ?? Unity(game); }
        catch { return null; }
    }

    static ConfigHint? Wtf(GameInstallation game)
    {
        var f = Path.Combine(game.InstallPath, "WTF", "Config.wtf");
        return File.Exists(f) ? new ConfigHint("World of Warcraft", f) : null;
    }

    static ConfigHint? Unreal(GameInstallation game)
    {
        if (!Directory.Exists(game.InstallPath)) return null;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var dir in Directory.EnumerateDirectories(game.InstallPath))
        {
            if (!Directory.Exists(Path.Combine(dir, "Binaries", "Win64"))) continue;
            var project = Path.GetFileName(dir);
            if (project.Equals("Engine", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var sub in new[] { "Windows", "WindowsNoEditor", "WinGDK" })
            {
                var ini = Path.Combine(local, project, "Saved", "Config", sub, "GameUserSettings.ini");
                if (File.Exists(ini)) return new ConfigHint("Unreal Engine", ini);
            }
            return new ConfigHint("Unreal Engine", "(settings file not found yet)");
        }
        return null;
    }

    static ConfigHint? Unity(GameInstallation game)
    {
        if (!Directory.Exists(game.InstallPath)) return null;
        var data = Directory.EnumerateDirectories(game.InstallPath, "*_Data").FirstOrDefault();
        if (data is null) return null;
        var appInfo = Path.Combine(data, "app.info");
        if (!File.Exists(appInfo)) return new ConfigHint("Unity", "(company/product unknown)");
        var lines = File.ReadAllLines(appInfo);
        if (lines.Length < 2) return new ConfigHint("Unity", "(company/product unknown)");
        var key = $@"Software\{lines[0].Trim()}\{lines[1].Trim()}";
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
        if (k is not null) return new ConfigHint("Unity", $@"HKCU\{key}");
        var lowLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", lines[0].Trim(), lines[1].Trim());
        return new ConfigHint("Unity", Directory.Exists(lowLow) ? lowLow : "(settings not found yet)");
    }
}
