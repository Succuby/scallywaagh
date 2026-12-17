using ScallyWaagh.Core;
using ScallyWaagh.Discovery;

namespace ScallyWaagh.Tests;

public class DiscoveryTests
{
    [Fact]
    public void Vdf_parses_nested_libraries()
    {
        var vdf = VdfNode.Parse("""
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "228980" "1" } }
                "1" { "path" "D:\\SteamLibrary" }
            }
            """);
        var libs = vdf.Child("libraryfolders")!.Children.Values.Select(c => c.Get("path")).ToList();
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], libs);
    }

    static void Manifest(string lib, string appId, string name, string dir)
    {
        Directory.CreateDirectory(Path.Combine(lib, "steamapps", "common", dir));
        File.WriteAllText(Path.Combine(lib, "steamapps", "common", dir, "game.exe"), "x");
        File.WriteAllText(Path.Combine(lib, "steamapps", $"appmanifest_{appId}.acf"),
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"name\"\t\t\"{name}\"\n\t\"installdir\"\t\t\"{dir}\"\n}}\n");
    }

    [Fact]
    public void Steam_finds_games_in_a_non_default_library_and_skips_tools()
    {
        using var t = new TempDir();
        var root = t.File("Steam");
        var lib2 = t.File("SteamLibrary");
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{root.Replace("\\", "\\\\")}\" }} \"1\" {{ \"path\" \"{lib2.Replace("\\", "\\\\")}\" }} }}");
        Manifest(root, "526870", "Satisfactory", "Satisfactory");
        Manifest(root, "228980", "Steamworks Common Redistributables", "Steamworks Shared");
        Manifest(lib2, "892970", "Valheim", "Valheim");

        var games = new SteamProvider(root).Discover(new DiscoveryContext([], [])).ToList();

        Assert.Equal(["Satisfactory", "Valheim"], games.Select(g => g.Name).OrderBy(n => n));
        Assert.All(games, g => Assert.Equal("Steam", g.Source));
        Assert.Contains(games, g => g.InstallPath.StartsWith(lib2));
    }

    sealed class ListProvider(string name, params GameInstallation[] games) : IGameDiscoveryProvider
    {
        public string Name => name;
        public IEnumerable<GameInstallation> Discover(DiscoveryContext context) => games;
    }

    sealed class BrokenProvider : IGameDiscoveryProvider
    {
        public string Name => "Broken";
        public IEnumerable<GameInstallation> Discover(DiscoveryContext context) => throw new IOException("boom");
    }

    [Fact]
    public void Duplicates_are_merged_and_a_broken_provider_does_not_stop_discovery()
    {
        var a = new GameInstallation("a", "Game", @"C:\Games\Game", "Steam");
        var b = new GameInstallation("b", "Game", @"c:\games\game\", "Folder scan");
        var c = new GameInstallation("c", "Other", @"C:\Games\Other", "Folder scan");
        var svc = new DiscoveryService([new ListProvider("one", a), new BrokenProvider(), new ListProvider("two", b, c)]);

        var r = svc.Discover(new DiscoveryContext([], []));

        Assert.Equal(2, r.Games.Count);
        Assert.Equal("Steam", r.Games.First(g => g.Name == "Game").Source);
        Assert.Single(r.Warnings);
    }

    [Fact]
    public void Folder_scan_lists_user_folders_with_executables_only()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.File(@"lib\HasExe"));
        File.WriteAllText(t.File(@"lib\HasExe\play.exe"), "x");
        File.WriteAllText(t.File(@"lib\HasExe\unins000.exe"), "x");
        Directory.CreateDirectory(t.File(@"lib\Empty"));

        var games = new FolderScanProvider().Discover(new DiscoveryContext([t.File("lib")], [], ScanDefaultGameFolders: false)).ToList();

        var g = Assert.Single(games);
        Assert.Equal("HasExe", g.Name);
        Assert.EndsWith("play.exe", g.ExecutablePath);
    }
}
