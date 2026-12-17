using System.Text.Json;
using Microsoft.Win32;
using ScallyWaagh.Core;

namespace ScallyWaagh.Discovery;

internal static class Exe
{
    static readonly string[] Skip = ["unins", "uninstall", "crash", "setup", "redist", "vcredist", "dxsetup", "dotnet", "updater", "report", "helper", "install", "cefprocess", "unitycrash", "easyanticheat", "battleye", "be_service", "eac"];

    /// <summary>Best-guess main executable: the largest non-utility .exe in the folder or one level down. Only used for display and running detection.</summary>
    public static string? Guess(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            var candidates = Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateDirectories(folder).Take(40).SelectMany(d =>
                {
                    try { return Directory.EnumerateFiles(d, "*.exe", SearchOption.TopDirectoryOnly); } catch { return []; }
                }));
            return candidates
                .Where(f => !Skip.Any(s => Path.GetFileName(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
                .Select(f => new FileInfo(f)).OrderByDescending(f => f.Length).FirstOrDefault()?.FullName;
        }
        catch { return null; }
    }

    public static bool HasExecutable(string folder) => Guess(folder) is not null;
}

public sealed class SteamProvider(string? steamRootOverride = null) : IGameDiscoveryProvider
{
    // Steam tools and runtimes that are not games.
    static readonly HashSet<string> NotGames = ["228980", "250820", "1070560", "1391110", "1628350", "1493710", "1826330", "2180100", "1161040", "1113280", "1887720", "961940"];

    public string Name => "Steam";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var root = steamRootOverride
                   ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                   ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (root is null) yield break;
        root = root.Replace('/', '\\');

        var libraries = new List<string> { root };
        var vdfPath = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            var vdf = VdfNode.Parse(File.ReadAllText(vdfPath));
            var folders = vdf.Child("libraryfolders") ?? vdf;
            foreach (var lib in folders.Children.Values)
                if (lib.Get("path") is string p) libraries.Add(p);
            foreach (var kv in folders.Values) // very old format: "1" "D:\\SteamLibrary"
                if (kv.Value.Contains(":\\") || kv.Value.Contains(":/")) libraries.Add(kv.Value);
        }

        foreach (var lib in libraries.Select(l => l.Replace('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                VdfNode? state;
                try { state = VdfNode.Parse(File.ReadAllText(acf)).Child("AppState"); } catch { continue; }
                if (state is null) continue;
                var appId = state.Get("appid");
                var name = state.Get("name");
                var dir = state.Get("installdir");
                if (appId is null || name is null || dir is null || NotGames.Contains(appId)) continue;
                if (name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)) continue;
                var install = Path.Combine(apps, "common", dir);
                if (!Directory.Exists(install)) continue;
                yield return new GameInstallation(GameInstallation.MakeId("steam", install), name, install, "Steam",
                    Exe.Guess(install), Cover(root, appId), appId, state.Get("buildid"));
            }
        }
    }

    static string? Cover(string root, string appId)
    {
        try
        {
            var dir = Path.Combine(root, "appcache", "librarycache", appId);
            if (Directory.Exists(dir))
            {
                foreach (var name in new[] { "library_600x900.jpg", "library_capsule.jpg", "header.jpg", "library_header.jpg" })
                {
                    var f = Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault();
                    if (f is not null) return f;
                }
            }
            var flat = Path.Combine(root, "appcache", "librarycache", $"{appId}_library_600x900.jpg");
            if (File.Exists(flat)) return flat;
            flat = Path.Combine(root, "appcache", "librarycache", $"{appId}_header.jpg");
            return File.Exists(flat) ? flat : null;
        }
        catch { return null; }
    }
}

public sealed class EpicProvider : IGameDiscoveryProvider
{
    public string Name => "Epic Games";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            GameInstallation? g = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                var name = r.TryGetProperty("DisplayName", out var n) ? n.GetString() : null;
                var loc = r.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                var exe = r.TryGetProperty("LaunchExecutable", out var e) ? e.GetString() : null;
                var isApp = r.TryGetProperty("bIsApplication", out var a) && a.ValueKind == JsonValueKind.True;
                if (name is not null && loc is not null && Directory.Exists(loc) && isApp)
                    g = new GameInstallation(GameInstallation.MakeId("epic", loc), name, loc, "Epic Games",
                        exe is null ? Exe.Guess(loc) : Path.Combine(loc, exe));
            }
            catch { }
            if (g is not null) yield return g;
        }
    }
}

public sealed class GogProvider : IGameDiscoveryProvider
{
    public string Name => "GOG";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (key is null) yield break;
        foreach (var id in key.GetSubKeyNames())
        {
            using var k = key.OpenSubKey(id);
            var name = k?.GetValue("gameName") as string;
            var path = k?.GetValue("path") as string;
            var exe = k?.GetValue("exe") as string;
            if (name is null || path is null || !Directory.Exists(path)) continue;
            yield return new GameInstallation(GameInstallation.MakeId("gog", path), name, path, "GOG", exe ?? Exe.Guess(path), null, id);
        }
    }
}

public sealed class UbisoftProvider : IGameDiscoveryProvider
{
    public string Name => "Ubisoft Connect";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (key is null) yield break;
        foreach (var id in key.GetSubKeyNames())
        {
            using var k = key.OpenSubKey(id);
            var path = (k?.GetValue("InstallDir") as string)?.Replace('/', '\\').TrimEnd('\\');
            if (path is null || !Directory.Exists(path)) continue;
            yield return new GameInstallation(GameInstallation.MakeId("ubisoft", path), Path.GetFileName(path), path, "Ubisoft Connect", Exe.Guess(path), null, id);
        }
    }
}

/// <summary>Games registered in Windows "Installed apps" by known game publishers (Battle.net, EA app, Riot, Rockstar...).</summary>
public sealed class UninstallRegistryProvider : IGameDiscoveryProvider
{
    static readonly (string Publisher, string Source)[] Publishers =
    [
        ("Blizzard Entertainment", "Battle.net"),
        ("Electronic Arts", "EA app"),
        ("Riot Games", "Riot Client"),
        ("Rockstar Games", "Rockstar Launcher"),
        ("Bethesda", "Bethesda"),
        ("Wargaming", "Wargaming"),
        ("Grinding Gear Games", "Standalone"),
        ("miHoYo", "HoYoPlay"),
        ("HoYoverse", "HoYoPlay"),
        ("Cognosphere", "HoYoPlay"),
        ("Square Enix", "Square Enix"),
        ("Bandai Namco", "Bandai Namco"),
        ("CD PROJEKT RED", "GOG"),
    ];

    static readonly string[] NotGames = ["Battle.net", "EA app", "Origin", "Riot Client", "Rockstar Games Launcher", "Rockstar Games Social Club", "Bethesda.net Launcher", "Wargaming.net Game Center", "HoYoPlay", "Ubisoft Connect", "Epic Games Launcher"];

    public string Name => "Installed apps";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var roots = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in roots)
        {
            using var key = hive.OpenSubKey(path);
            if (key is null) continue;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var k = key.OpenSubKey(sub);
                var publisher = k?.GetValue("Publisher") as string;
                var name = k?.GetValue("DisplayName") as string;
                var loc = (k?.GetValue("InstallLocation") as string)?.Trim('"').TrimEnd('\\');
                if (publisher is null || name is null || string.IsNullOrWhiteSpace(loc) || !Directory.Exists(loc)) continue;
                var match = Publishers.FirstOrDefault(p => publisher.Contains(p.Publisher, StringComparison.OrdinalIgnoreCase));
                if (match.Publisher is null) continue;
                if (NotGames.Any(n => name.Equals(n, StringComparison.OrdinalIgnoreCase))) continue;
                if ((k!.GetValue("SystemComponent") as int?) == 1) continue;
                yield return new GameInstallation(GameInstallation.MakeId(match.Source, loc), name, loc, match.Source, Exe.Guess(loc));
            }
        }
    }
}

/// <summary>Xbox / Microsoft Store games installed under &lt;drive&gt;\XboxGames (or a folder named in .GamingRoot). Read-only.</summary>
public sealed class XboxProvider : IGameDiscoveryProvider
{
    public string Name => "Xbox";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var roots = new List<string> { Path.Combine(drive.Name, "XboxGames") };
            var marker = Path.Combine(drive.Name, ".GamingRoot");
            if (File.Exists(marker)) roots.AddRange(ReadGamingRoot(marker, drive.Name));
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            {
                foreach (var dir in SafeDirs(root))
                {
                    var name = Path.GetFileName(dir);
                    if (name.Equals("GameSave", StringComparison.OrdinalIgnoreCase)) continue;
                    var content = Path.Combine(dir, "Content");
                    var install = Directory.Exists(content) ? content : dir;
                    if (!Exe.HasExecutable(install)) continue;
                    yield return new GameInstallation(GameInstallation.MakeId("xbox", install), name, install, "Xbox", Exe.Guess(install));
                }
            }
        }
    }

    /// <summary>.GamingRoot: "RGBX" magic, a 4-byte count, then UTF-16 NUL-terminated folder names relative to the drive.</summary>
    static IEnumerable<string> ReadGamingRoot(string file, string drive)
    {
        var result = new List<string>();
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length > 8 && bytes[0] == 'R' && bytes[1] == 'G' && bytes[2] == 'B' && bytes[3] == 'X')
            {
                var text = System.Text.Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8);
                foreach (var part in text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    if (part.All(c => !char.IsControl(c))) result.Add(Path.Combine(drive, part.TrimStart('\\')));
            }
        }
        catch { }
        return result;
    }

    internal static IEnumerable<string> SafeDirs(string root)
    {
        try { return Directory.GetDirectories(root); } catch { return []; }
    }
}

/// <summary>
/// Opt-in folder scan: well-known game folders at each drive root (any folder whose name ends in "Games", e.g. "Games",
/// "GOG Games") plus folders the user adds. Never scans whole disks.
/// </summary>
public sealed class FolderScanProvider : IGameDiscoveryProvider
{
    public string Name => "Folder scan";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var roots = new List<(string Path, string Source)>();
        if (context.ScanDefaultGameFolders)
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                foreach (var dir in XboxProvider.SafeDirs(drive.Name))
                {
                    var n = Path.GetFileName(dir);
                    if (n.EndsWith("Games", StringComparison.OrdinalIgnoreCase) && !n.Equals("XboxGames", StringComparison.OrdinalIgnoreCase)
                        && !n.Equals("Epic Games", StringComparison.OrdinalIgnoreCase))
                        roots.Add((dir, n.Contains("GOG", StringComparison.OrdinalIgnoreCase) ? "GOG" : "Folder scan"));
                }
        }
        roots.AddRange(context.ExtraScanFolders.Select(f => (f, "Folder scan")));

        foreach (var (root, source) in roots.DistinctBy(r => r.Path.ToLowerInvariant()))
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in XboxProvider.SafeDirs(root))
            {
                var exe = Exe.Guess(dir);
                if (exe is null) continue;
                yield return new GameInstallation(GameInstallation.MakeId(source, dir), GogName(dir) ?? Path.GetFileName(dir), dir, source, exe);
            }
        }
    }

    static string? GogName(string dir)
    {
        try
        {
            var info = Directory.EnumerateFiles(dir, "goggame-*.info").FirstOrDefault();
            if (info is null) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(info));
            return doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        }
        catch { return null; }
    }
}

public sealed class ManualProvider : IGameDiscoveryProvider
{
    public string Name => "Manual";
    public IEnumerable<GameInstallation> Discover(DiscoveryContext context) => context.ManualGames.Where(g => Directory.Exists(g.InstallPath));
}
