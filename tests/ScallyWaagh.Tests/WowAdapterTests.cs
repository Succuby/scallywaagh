using System.Text;
using ScallyWaagh.Changes;
using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;

namespace ScallyWaagh.Tests;

public class WowAdapterTests
{
    static GameInstallation Forever(string path) =>
        new(GameInstallation.MakeId("battle.net", path), "World of Warcraft Forever", path, "Battle.net", Path.Combine(path, "Wow.exe"), null, "wowf", "1.60.1.71427");

    static (TempDir Dir, string Config, WowAdapter Adapter, GameInstallation Game) Setup()
    {
        var t = new TempDir();
        Directory.CreateDirectory(t.File("WTF"));
        var config = t.File(@"WTF\Config.wtf");
        File.Copy(TestData.Fixture("wow-forever-Config.wtf"), config);
        var game = Forever(t.Path);
        return (t, config, new WowAdapter(game), game);
    }

    [Fact]
    public void Reads_the_real_forever_settings()
    {
        var (t, _, a, _) = Setup();
        using var _t = t;
        var cur = a.ReadCurrent();
        Assert.Equal("3840x2160", cur["GxFullscreenResolution"]);
        Assert.Equal("1", cur["RenderScale"]);
        Assert.Equal("60", cur["maxFPS"]);
        Assert.Equal("3", cur["graphicsShadowQuality"]);
        Assert.Equal("4", cur["textureFilteringMode"]);
        Assert.Null(cur["ffxGlow"]); // not in the file: reported, never created
    }

    [Fact]
    public void Round_trip_is_byte_identical_and_edits_touch_only_their_line()
    {
        var (t, config, a, _) = Setup();
        using var _t = t;
        var bytes = File.ReadAllBytes(config);
        Assert.Equal(bytes, WtfDocument.Parse(bytes).ToBytes());

        var before = File.ReadAllLines(config);
        a.Write(new Dictionary<string, string> { ["graphicsShadowQuality"] = "1" });
        var after = File.ReadAllLines(config);
        var changed = before.Zip(after).Where(p => p.First != p.Second).ToList();
        Assert.Single(changed);
        Assert.Equal("SET graphicsShadowQuality \"1\"", changed[0].Second);
        Assert.Contains("SET raidGraphicsShadowQuality \"3\"", after); // raid settings untouched
        Assert.Contains("SET accountName \"redacted\"", after);
    }

    [Fact]
    public void Frame_cap_turns_the_limit_switch_on_and_unlimited_turns_it_off()
    {
        var (t, config, a, _) = Setup();
        using var _t = t;
        a.Write(new Dictionary<string, string> { ["maxFPS"] = "30" });
        Assert.Contains("SET maxFPS \"30\"", File.ReadAllLines(config));
        Assert.Contains("SET useMaxFPS \"1\"", File.ReadAllLines(config));
        a.Write(new Dictionary<string, string> { ["maxFPS"] = "0" });
        Assert.Contains("SET useMaxFPS \"0\"", File.ReadAllLines(config));
        Assert.Equal("0", a.ReadCurrent()["maxFPS"]);
    }

    [Fact]
    public void Missing_keys_and_unexpected_lines_fail_closed()
    {
        var (t, config, a, _) = Setup();
        using var _t = t;
        var original = File.ReadAllBytes(config);
        Assert.Throws<AdapterFormatException>(() => a.Write(new Dictionary<string, string> { ["ffxGlow"] = "0" }));
        Assert.Equal(original, File.ReadAllBytes(config));
        File.AppendAllText(config, "this is not a setting\r\n");
        Assert.False(a.Probe().ConfigFound);
    }

    [Fact]
    public void Only_verified_editions_get_the_adapter()
    {
        var registry = AdapterRegistry.CreateDefault();
        Assert.IsType<WowAdapter>(registry.Resolve(Forever(@"C:\WoW\_forever_")));
        Assert.Null(registry.Resolve(new GameInstallation("r", "World of Warcraft", @"C:\WoW\_retail_", "Battle.net", null, null, "wow")));
        Assert.Null(registry.Resolve(new GameInstallation("f", "Battle for Azeroth Reforged", @"C:\Firestorm\BfA", "Firestorm")));
    }

    [Fact]
    public void Full_apply_and_restore_through_the_change_service()
    {
        var (t, config, a, game) = Setup();
        using var _t = t;
        var original = File.ReadAllBytes(config);
        var paths = new AppPaths(t.File("app"));
        paths.Ensure();
        var svc = new ChangeService(paths, new HistoryRepository(paths), new FakeProcesses());
        var r = svc.Apply(game, a, new Dictionary<string, string> { ["graphicsSSAO"] = "1", ["vsync"] = "1" });
        Assert.True(r.Success, r.Message);
        Assert.Equal("1.60.1.71427", r.Record!.GameVersion);
        Assert.True(svc.Restore(game, a, r.Record).Success);
        Assert.Equal(original, File.ReadAllBytes(config));
    }

    [Fact]
    public void Running_wow_blocks_the_write()
    {
        var (t, config, a, game) = Setup();
        using var _t = t;
        var original = File.ReadAllBytes(config);
        var paths = new AppPaths(t.File("app"));
        paths.Ensure();
        var svc = new ChangeService(paths, new HistoryRepository(paths), new FakeProcesses { Running = true });
        Assert.False(svc.Apply(game, a, new Dictionary<string, string> { ["vsync"] = "1" }).Success);
        Assert.Equal(original, File.ReadAllBytes(config));
    }
}

public class RenderScaleUnitTests
{
    [Theory]
    [InlineData(25, "0.67")]
    [InlineData(50, "0.77")]
    [InlineData(75, "1")]
    public void Wow_fractional_render_scale_follows_the_budget(int budget, string expected)
    {
        var adapter = new WowAdapter(new GameInstallation("w", "WoW", @"C:\x", "Battle.net", null, null, "wowf"), TestData.Fixture("wow-forever-Config.wtf"));
        var display = TestData.Display(3840, 2160, 60);
        var p = new GameProfile(); p.SetOverall(budget);
        var r = new RuleBasedRecommendationEngine().Recommend(new RecommendationInput(TestData.Game("WoW", "wowf"), adapter.Settings, adapter.ReadCurrent(),
            p, new PersonalPreferences(), TestData.System(display), display));
        Assert.Equal(expected, r.Items.Single(i => i.Setting.Id == "RenderScale").Proposed);
        Assert.Equal(100, RuleBasedRecommendationEngine.RenderScalePercent("1"));
        Assert.Equal(77, RuleBasedRecommendationEngine.RenderScalePercent("77"));
    }
}
