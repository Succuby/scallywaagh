using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;

namespace ScallyWaagh.Tests;

public class RecommendationTests
{
    static readonly RuleBasedRecommendationEngine Engine = new();

    static Recommendation Satisfactory(DisplayInfo display, GameProfile profile, PersonalPreferences? prefs = null)
    {
        var adapter = new SatisfactoryAdapter(TestData.Fixture("satisfactory-GameUserSettings.ini"));
        return Engine.Recommend(new RecommendationInput(TestData.Game(), adapter.Settings, adapter.ReadCurrent(), profile,
            prefs ?? new PersonalPreferences(), TestData.System(display), display));
    }

    static Recommendation Valheim(GameProfile profile, PersonalPreferences prefs, GameInstallation? game = null)
    {
        var adapter = new ValheimAdapter(TestData.ValheimRegistry());
        var display = TestData.Display(3840, 2160, 60);
        return Engine.Recommend(new RecommendationInput(game ?? TestData.Game("Valheim", "892970"), adapter.Settings, adapter.ReadCurrent(), profile,
            prefs, TestData.System(display), display));
    }

    static string? Proposed(Recommendation r, string id) => r.Items.Single(i => i.Setting.Id == id).Proposed;

    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(75)]
    [InlineData(100)]
    public void Four_k_desktop_keeps_four_k_output_at_every_budget(int budget)
    {
        var p = new GameProfile(); p.SetOverall(budget);
        var r = Satisfactory(TestData.Display(3840, 2160, 60), p);
        Assert.Equal("3840x2160", Proposed(r, "resolution"));
    }

    [Fact]
    public void Desktop_mode_is_the_reference_not_the_native_mode()
    {
        var r = Satisfactory(TestData.Display(2560, 1440, 144), new GameProfile());
        Assert.Equal("2560x1440", Proposed(r, "resolution"));
    }

    [Fact]
    public void Sixty_and_144_hz_get_different_frame_caps()
    {
        var p = new GameProfile();
        var at60 = Proposed(Satisfactory(TestData.Display(3840, 2160, 60), p), "FrameRateLimit");
        var at144 = Proposed(Satisfactory(TestData.Display(3840, 2160, 144), p), "FrameRateLimit");
        Assert.Equal("60.000000", at60);
        Assert.Equal("144.000000", at144);
    }

    [Fact]
    public void Lower_render_scale_is_labelled_as_not_native()
    {
        var p = new GameProfile(); p.SetOverall(25);
        var item = Satisfactory(TestData.Display(3840, 2160, 60), p).Items.Single(i => i.Setting.Id == "r.screenpercentage");
        Assert.Contains("not native", item.Reason);
    }

    [Fact]
    public void Infeasible_four_k_budget_is_reported_not_hidden()
    {
        var p = new GameProfile(); p.SetOverall(25);
        var r = Satisfactory(TestData.Display(3840, 2160, 60), p);
        Assert.Contains(r.Warnings, w => w.Contains("25% GPU target"));
    }

    [Fact]
    public void Higher_refresh_available_is_pointed_out()
    {
        var r = Satisfactory(TestData.Display(3840, 2160, 30, 60), new GameProfile());
        Assert.Contains(r.Warnings, w => w.Contains("also offers 60 Hz"));
        Assert.Equal("30.000000", Proposed(r, "FrameRateLimit"));
    }

    [Theory]
    [InlineData(25, QualityPreference.Performance)]
    [InlineData(50, QualityPreference.Balanced)]
    [InlineData(75, QualityPreference.Quality)]
    [InlineData(100, QualityPreference.Quality)]
    public void Motion_blur_off_preference_applies_at_every_budget_and_preset(int budget, QualityPreference pref)
    {
        var prefs = new PersonalPreferences(); prefs.Global["motion-blur"] = EffectChoice.AlwaysOff;
        var p = new GameProfile { Preference = pref }; p.SetOverall(budget);
        var item = Valheim(p, prefs).Items.Single(i => i.Setting.EffectId == "motion-blur");
        Assert.Equal("0", item.Proposed);
        Assert.Equal(RecommendationSource.Preference, item.Source);
    }

    [Fact]
    public void Per_game_exception_beats_global_preference()
    {
        var game = TestData.Game("Valheim", "892970");
        var prefs = new PersonalPreferences();
        prefs.Global["bloom"] = EffectChoice.AlwaysOff;
        prefs.PerGame[game.Id] = new() { ["bloom"] = EffectChoice.AlwaysOn };
        Assert.Equal("1", Proposed(Valheim(new GameProfile(), prefs, game), "Bloom_h211510662"));
    }

    [Fact]
    public void Screen_flashes_off_turns_the_reduce_option_on()
    {
        var prefs = new PersonalPreferences(); prefs.Global["screen-flashes"] = EffectChoice.AlwaysOff;
        Assert.Equal("1", Proposed(Valheim(new GameProfile(), prefs), "ReduceFlashingLights_h3763746072"));
    }

    [Fact]
    public void No_preference_leaves_effects_alone()
    {
        var r = Valheim(new GameProfile(), new PersonalPreferences());
        Assert.All(r.Items.Where(i => i.Setting.Role == SettingRole.Effect), i => Assert.False(i.IsChange));
    }

    [Fact]
    public void Custom_override_survives_preset_changes()
    {
        var p = new GameProfile();
        p.CustomOverrides["sg.ShadowQuality"] = "3";
        foreach (var b in Budgets.Allowed)
        {
            p.SetOverall(b);
            Assert.Equal("3", Proposed(Satisfactory(TestData.Display(3840, 2160, 60), p), "sg.ShadowQuality"));
        }
    }

    [Fact]
    public void Budgets_only_accept_25_50_75_100()
    {
        var p = new GameProfile { CpuBudget = 33, GpuBudget = 50 };
        p.Normalize();
        Assert.Equal(75, p.CpuBudget);
        Assert.Equal(50, p.GpuBudget);
        Assert.True(p.AdvancedDiffers);
    }

    [Fact]
    public void Unknown_display_capabilities_stay_unknown()
    {
        var d = TestData.Display(1920, 1080, 60);
        Assert.Equal(Tri.Unknown, d.HdrSupported);
        Assert.Equal("Unknown", Format.Tri(d.HdrSupported));
    }
}
