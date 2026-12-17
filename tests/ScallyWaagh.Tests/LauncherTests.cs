using System.Text;
using ScallyWaagh.Core;
using ScallyWaagh.Discovery;
using ScallyWaagh.Windows;

namespace ScallyWaagh.Tests;

public class LauncherTests
{
    /// <summary>Byte layout copied from a real product.db: product code tokens, then a length byte, then the install path.</summary>
    static byte[] ProductDb(string root) => Encoding.UTF8.GetBytes(
        "\n\u0005agent\u0012\u0005agent\u001a\u001fC:/ProgramData/Battle.net/Agent\u0012\u0002eu" +
        "\n\u0003bna\u001a!C:/Program Files (x86)/Battle.net" +
        "\n\u0007hs_beta\u0012\u0003hsb\u001a\"" + root.Replace('\\', '/') + "/Hearthstone\u0012\u0002eu" +
        "\n\u0002w3\u0012\u0002w3\u001a#" + root.Replace('\\', '/') + "/Warcraft III\u0012\u0002eu" +
        "\n\u0004wowf\u0012\u0004wowf\u001a(" + root.Replace('\\', '/') + "/World of Warcraft\u0012\u0002eu");

    static void Exe(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[1000]); }

    [Fact]
    public void Product_db_pairs_codes_with_paths()
    {
        var installs = BattleNetProvider.ReadInstalls(ProductDb(@"D:\Games"));
        Assert.Contains(("hsb", @"D:\Games\Hearthstone"), installs);
        Assert.Contains(("w3", @"D:\Games\Warcraft III"), installs);
        Assert.Contains(("wowf", @"D:\Games\World of Warcraft"), installs);
        Assert.Contains(installs, i => i.Code == "agent");
    }

    [Fact]
    public void Each_wow_edition_is_its_own_game_and_other_blizzard_games_are_listed()
    {
        using var t = new TempDir();
        var wow = t.File("World of Warcraft");
        Exe(Path.Combine(wow, "_forever_", "Wow.exe"));
        Exe(Path.Combine(wow, "_retail_", "Wow.exe"));
        Directory.CreateDirectory(Path.Combine(wow, "_classic_beta_")); // leftover without a game
        File.WriteAllText(Path.Combine(wow, "_forever_", ".flavor.info"), "Product Flavor!STRING:0\nwowf\n");
        File.WriteAllText(Path.Combine(wow, ".build.info"),
            "Branch!STRING:0|Active!DEC:1|Version!STRING:0|Product!STRING:0\neu|1|1.60.1.71427|wowf\neu|1|11.2.0.1|wow\n");
        Exe(Path.Combine(t.File("Warcraft III"), "_retail_", "x86_64", "Warcraft III.exe")); // has a _retail_ folder but is not WoW
        File.WriteAllText(Path.Combine(t.File("Warcraft III"), ".build.info"), "Product!STRING:0\nw3\n");
        Exe(Path.Combine(t.File("Hearthstone"), "Hearthstone.exe"));
        File.WriteAllBytes(Path.Combine(t.File("Hearthstone"), "BlizzardBrowser.exe"), new byte[5000]);
        var db = t.File("product.db");
        File.WriteAllBytes(db, ProductDb(t.Path));

        var games = new BattleNetProvider(db).Discover(new DiscoveryContext([], [])).ToList();

        var forever = Assert.Single(games, g => g.Name == "World of Warcraft Forever");
        Assert.EndsWith(@"_forever_", forever.InstallPath);
        Assert.Equal("1.60.1.71427", forever.Version);
        Assert.Single(games, g => g.Name == "World of Warcraft");
        Assert.DoesNotContain(games, g => g.Name.Contains("Beta"));
        Assert.EndsWith("Warcraft III.exe", Assert.Single(games, g => g.Name == "Warcraft III").ExecutablePath);
        Assert.EndsWith("Hearthstone.exe", Assert.Single(games, g => g.Name == "Hearthstone").ExecutablePath);
        Assert.DoesNotContain(games, g => g.InstallPath.Contains("Battle.net"));
    }

    [Fact]
    public void Firestorm_installs_are_read_without_touching_login_data()
    {
        using var t = new TempDir();
        var game = t.File("Battle for Azeroth Reforged");
        Exe(Path.Combine(game, "Wow.exe"));
        var json = t.File("installs.json");
        File.WriteAllText(json, $$"""{ "6": { "executable": "WoW.exe", "install_path": "{{game.Replace("\\", "\\\\")}}" } }""");
        File.WriteAllText(t.File("auth.json"), "secret");

        var g = Assert.Single(new FirestormProvider(json).Discover(new DiscoveryContext([], [])));
        Assert.Equal("Battle for Azeroth Reforged", g.Name);
        Assert.Equal("Firestorm", g.Source);
    }

    [Fact]
    public void Two_games_with_the_same_exe_name_are_told_apart_by_folder()
    {
        var forever = new GameInstallation("a", "WoW Forever", @"C:\WoW\_forever_", "Battle.net", @"C:\WoW\_forever_\Wow.exe");
        var firestorm = new GameInstallation("b", "BfA Reforged", @"C:\Firestorm\BfA", "Firestorm", @"C:\Firestorm\BfA\Wow.exe");
        var running = new List<ProcessMonitor.ProcessEntry> { new("Wow", GameInstallation.NormalizePath(@"C:\WoW\_forever_\Wow.exe")) };
        Assert.True(ProcessMonitor.IsRunningIn(running, forever, []));
        Assert.False(ProcessMonitor.IsRunningIn(running, firestorm, []));
        // If Windows hides the location, fall back to the name (fail closed: better "running" than editing a running game)
        var hidden = new List<ProcessMonitor.ProcessEntry> { new("Wow", null) };
        Assert.True(ProcessMonitor.IsRunningIn(hidden, firestorm, []));
    }
}
