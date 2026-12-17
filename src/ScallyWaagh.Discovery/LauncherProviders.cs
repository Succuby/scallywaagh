using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScallyWaagh.Core;

namespace ScallyWaagh.Discovery;

/// <summary>
/// Battle.net: reads the Agent's product.db (read-only) for every Blizzard install. World of Warcraft keeps several
/// editions in one folder (_retail_, _classic_, _classic_era_, _forever_...), and each edition is listed as its own game.
/// </summary>
public sealed class BattleNetProvider(string? productDbOverride = null) : IGameDiscoveryProvider
{
    public string Name => "Battle.net";

    static readonly Dictionary<string, string> ProductNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["w3"] = "Warcraft III", ["hsb"] = "Hearthstone", ["hs_beta"] = "Hearthstone", ["d3"] = "Diablo III", ["fenris"] = "Diablo IV",
        ["osi"] = "Diablo II: Resurrected", ["anbs"] = "Diablo Immortal", ["pro"] = "Overwatch 2", ["s2"] = "StarCraft II", ["s1"] = "StarCraft: Remastered",
        ["hero"] = "Heroes of the Storm", ["wlby"] = "Crash Bandicoot 4", ["viper"] = "Call of Duty: Black Ops 4", ["odin"] = "Call of Duty: Modern Warfare",
        ["auks"] = "Call of Duty", ["rtro"] = "Blizzard Arcade Collection", ["gryphon"] = "Warcraft Rumble",
    };

    static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase) { "agent", "bna", "battle.net", "bts" };

    /// <summary>WoW edition folders. Unknown _name_ folders still appear, named after the folder.</summary>
    static readonly Dictionary<string, string> WowFlavors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["_retail_"] = "World of Warcraft", ["_classic_"] = "World of Warcraft Classic", ["_classic_era_"] = "World of Warcraft Classic Era",
        ["_classic_ptr_"] = "World of Warcraft Classic PTR", ["_classic_era_ptr_"] = "World of Warcraft Classic Era PTR", ["_ptr_"] = "World of Warcraft PTR",
        ["_xptr_"] = "World of Warcraft Experimental PTR", ["_beta_"] = "World of Warcraft Beta", ["_classic_beta_"] = "World of Warcraft Classic Beta",
        ["_forever_"] = "World of Warcraft Forever", ["_anniversary_"] = "World of Warcraft Anniversary",
    };

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var db = productDbOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net", "Agent", "product.db");
        if (!File.Exists(db)) yield break;
        foreach (var (code, path) in ReadInstalls(File.ReadAllBytes(db)))
        {
            if (NotGames.Contains(code) || !Directory.Exists(path)) continue;
            if (path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), StringComparison.OrdinalIgnoreCase)) continue; // Battle.net's own data
            if (code.StartsWith("wow", StringComparison.OrdinalIgnoreCase) && IsWowRoot(path))
            {
                foreach (var g in WowEditions(path)) yield return g;
                continue;
            }
            var name = ProductNames.GetValueOrDefault(code) ?? Path.GetFileName(path);
            yield return new GameInstallation(GameInstallation.MakeId("battle.net", path), name, path, "Battle.net", ExeGuess(path), null, code);
        }
    }

    /// <summary>product.db is protobuf; each install record holds its product code just before its install path. Only those two are read.</summary>
    public static List<(string Code, string Path)> ReadInstalls(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);
        var result = new List<(string, string)>();
        var tokens = Regex.Matches(text, @"[\x20-\x7E]{2,}").Select(m => (m.Index, Value: m.Value)).ToList();
        for (int i = 0; i < tokens.Count; i++)
        {
            var m = Regex.Match(tokens[i].Value, @"[A-Za-z]:[/\\][^\x00-\x1F""]+");
            if (!m.Success) continue;
            var path = m.Value.Replace('/', '\\').TrimEnd('\\');
            // nearest preceding short product-code token
            string? code = null;
            for (int j = i - 1; j >= Math.Max(0, i - 3) && code is null; j--)
            {
                var t = tokens[j].Value.Trim();
                if (Regex.IsMatch(t, @"^[a-z0-9_.]{2,16}$")) code = t;
            }
            if (code is not null && !result.Any(r => r.Item2.Equals(path, StringComparison.OrdinalIgnoreCase))) result.Add((code, path));
        }
        return result;
    }

    static bool IsWowRoot(string path) =>
        File.Exists(Path.Combine(path, ".build.info")) && Directory.EnumerateDirectories(path, "_*_").Any();

    static IEnumerable<GameInstallation> WowEditions(string root)
    {
        var versions = BuildInfoVersions(Path.Combine(root, ".build.info"));
        foreach (var dir in Directory.EnumerateDirectories(root, "_*_"))
        {
            var folder = Path.GetFileName(dir);
            var exe = Directory.EnumerateFiles(dir, "Wow*.exe").Where(f => !Path.GetFileName(f).Contains("Error", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            if (exe is null) continue; // leftover folder of a removed edition
            var product = ReadFlavor(dir);
            var name = WowFlavors.GetValueOrDefault(folder) ?? $"World of Warcraft ({folder.Trim('_').Replace('_', ' ')})";
            yield return new GameInstallation(GameInstallation.MakeId("battle.net", dir), name, dir, "Battle.net", exe, null, product,
                product is not null ? versions.GetValueOrDefault(product) : null);
        }
    }

    static string? ReadFlavor(string dir)
    {
        try
        {
            var f = Path.Combine(dir, ".flavor.info");
            return File.Exists(f) ? File.ReadAllLines(f).Skip(1).FirstOrDefault()?.Trim() : null;
        }
        catch { return null; }
    }

    /// <summary>.build.info is a pipe-separated table with a header row; returns Product -> Version for active rows.</summary>
    public static Dictionary<string, string> BuildInfoVersions(string file)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var lines = File.ReadAllLines(file);
            if (lines.Length < 2) return map;
            var header = lines[0].Split('|').Select(h => h.Split('!')[0]).ToList();
            int pi = header.IndexOf("Product"), vi = header.IndexOf("Version");
            if (pi < 0 || vi < 0) return map;
            foreach (var row in lines.Skip(1).Select(l => l.Split('|')).Where(r => r.Length > Math.Max(pi, vi)))
                if (row[pi].Length > 0 && row[vi].Length > 0) map[row[pi]] = row[vi];
        }
        catch { }
        return map;
    }

    static string? ExeGuess(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .Where(f => !Regex.IsMatch(Path.GetFileName(f), "launcher|error|crash|unins|setup|agent|browser|helper", RegexOptions.IgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }
}

/// <summary>Firestorm Launcher (private-server WoW client launcher): reads its installs.json. Login data in the same folder is never read.</summary>
public sealed class FirestormProvider(string? installsJsonOverride = null) : IGameDiscoveryProvider
{
    public string Name => "Firestorm";

    public IEnumerable<GameInstallation> Discover(DiscoveryContext context)
    {
        var file = installsJsonOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.firestorm.launcher", "installs.json");
        if (!File.Exists(file)) yield break;
        var list = new List<GameInstallation>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var path = p.Value.TryGetProperty("install_path", out var ip) ? ip.GetString() : null;
                var exe = p.Value.TryGetProperty("executable", out var ex) ? ex.GetString() : null;
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) continue;
                var exePath = exe is null ? null : Path.Combine(path, exe);
                list.Add(new GameInstallation(GameInstallation.MakeId("firestorm", path), Path.GetFileName(path.TrimEnd('\\')), path, "Firestorm",
                    exePath is not null && File.Exists(exePath) ? exePath : null, null, $"firestorm-{p.Name}"));
            }
        }
        catch { }
        foreach (var g in list) yield return g;
    }
}
