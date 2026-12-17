using System.Diagnostics;
using ScallyWaagh.Core;
using ScallyWaagh.Discovery;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

namespace ScallyWaagh.Tests;

public class CleanupPolicyTests
{
    static ProcessView V(string name, ProcessCategory cat, bool window = true, string? allow = null, string? path = null) =>
        new(1, name, path ?? $@"C:\Apps\{name}.exe", "Pub", cat, "reason", 0, 1000, null, window, allow, [], DateTimeOffset.Now);

    static CleanupSettings On() => new() { AutomaticEnabled = true, Mode = CleanupMode.RememberApprovedApps };

    [Theory]
    [InlineData(ProcessCategory.Protected)]
    [InlineData(ProcessCategory.GameDependency)]
    [InlineData(ProcessCategory.Unknown)]
    public void Protected_game_and_unknown_processes_are_never_eligible(ProcessCategory cat)
    {
        var s = On();
        s.ApprovedApps.Add(new ApprovedApp(@"C:\Apps\x.exe", "x", null)); // even if somehow approved
        Assert.False(CleanupPolicy.AutomaticEligibility(V("x", cat), s, null).Eligible);
        Assert.False(CleanupPolicy.ManualEligible(V("x", cat)));
    }

    [Fact]
    public void Allowlisted_app_is_eligible_unless_opted_out()
    {
        var s = On();
        var copilot = V("Copilot", ProcessCategory.OptionalBackground, allow: "copilot");
        Assert.True(CleanupPolicy.AutomaticEligibility(copilot, s, null).Eligible);
        s.DisabledAllowlistIds.Add("copilot");
        Assert.False(CleanupPolicy.AutomaticEligibility(copilot, s, null).Eligible);
    }

    [Fact]
    public void Pinned_voice_chat_is_never_closed_even_when_approved()
    {
        var s = On();
        var discord = V("Discord", ProcessCategory.UserApplication);
        s.ApprovedApps.Add(new ApprovedApp(discord.Path!, "Discord", null));
        Assert.True(CleanupPolicy.AutomaticEligibility(discord, s, null).Eligible);
        s.PinnedApps.Add("Discord");
        Assert.False(CleanupPolicy.AutomaticEligibility(discord, s, null).Eligible);
    }

    [Fact]
    public void Per_game_keep_list_applies_only_to_that_game()
    {
        var s = On();
        var obs = V("obs64", ProcessCategory.UserApplication);
        s.ApprovedApps.Add(new ApprovedApp(obs.Path!, "obs64", null));
        s.PerGameKeep["game-a"] = new(StringComparer.OrdinalIgnoreCase) { "obs64" };
        Assert.False(CleanupPolicy.AutomaticEligibility(obs, s, "game-a").Eligible);
        Assert.True(CleanupPolicy.AutomaticEligibility(obs, s, "game-b").Eligible);
    }

    [Fact]
    public void Unapproved_user_apps_and_windowless_apps_are_skipped()
    {
        var s = On();
        Assert.False(CleanupPolicy.AutomaticEligibility(V("chrome", ProcessCategory.UserApplication), s, null).Eligible);
        Assert.False(CleanupPolicy.AutomaticEligibility(V("Copilot", ProcessCategory.OptionalBackground, window: false, allow: "copilot"), s, null).Eligible);
    }

    [Fact]
    public void Approval_only_counts_in_remember_mode()
    {
        var s = On();
        var app = V("tool", ProcessCategory.UserApplication);
        s.ApprovedApps.Add(new ApprovedApp(app.Path!, "tool", null));
        s.Mode = CleanupMode.AskBeforeClosing;
        Assert.False(CleanupPolicy.AutomaticEligibility(app, s, null).Eligible);
    }

    [Fact]
    public void Cleanup_that_is_switched_off_does_nothing()
    {
        using var t = new TempDir();
        var runner = new CleanupRunner(new BackgroundAppService(), new CleanupLog(new AppPaths(t.Path)));
        Assert.Null(runner.RunForGame(TestData.Game(), [], new CleanupSettings { AutomaticEnabled = false }));
        Assert.False(File.Exists(t.File("cleanup-log.json")));
    }

    [Fact]
    public void Allowlist_matches_by_protected_package_folder_not_by_name()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.Equal("copilot", BloatwareAllowlist.Match($@"{pf}\WindowsApps\Microsoft.Copilot_1.25.0_x64__8wekyb3d8bbwe\Copilot.exe")?.Id);
        Assert.Null(BloatwareAllowlist.Match(@"C:\Users\me\Downloads\Copilot.exe"));
        Assert.Null(BloatwareAllowlist.Match($@"{pf} (x86)\Microsoft\EdgeWebView\Application\msedgewebview2.exe"));
        Assert.Null(BloatwareAllowlist.Match($@"{pf}\WindowsApps\Microsoft.MicrosoftEdge.Stable_1_x64\msedge.exe"));
    }

    [Fact]
    public void Network_and_remote_access_services_are_not_on_the_allowlist()
    {
        Assert.DoesNotContain(BloatwareAllowlist.Entries, e =>
            e.PackagePrefix.Contains("RasMan", StringComparison.OrdinalIgnoreCase) || e.PackagePrefix.Contains("Tapi", StringComparison.OrdinalIgnoreCase)
            || e.PackagePrefix.Contains("Edge", StringComparison.OrdinalIgnoreCase) || e.PackagePrefix.Contains("WebView", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Summary_counts_only_real_results()
    {
        var s = new CleanupSummary([
            new(DateTimeOffset.Now, "G", "A", "closed", ""), new(DateTimeOffset.Now, "G", "B", "closed", ""), new(DateTimeOffset.Now, "G", "C", "skipped", "")]);
        Assert.Equal("Closed 2 optional apps; skipped 1 protected/active app.", s.Text);
    }
}

public class AdaptiveTests
{
    static readonly SatisfactoryAdapter Adapter = new(TestData.Fixture("satisfactory-GameUserSettings.ini"));

    static SessionRecord Session(double? gpu, double? cpu = 30, int minutes = 20, string display = "3840x2160 @ 60 Hz", string? version = "1", int gpuBudget = 75) =>
        new("s1", "g", "Satisfactory", DateTimeOffset.Now.AddMinutes(-minutes), DateTimeOffset.Now, minutes * 6, cpu, cpu, 40, 8L << 30, gpu, gpu, gpu,
            display, 75, 75, gpuBudget, QualityPreference.Balanced, Tri.Yes, version, null, 32L << 30);

    static AdaptiveResult Advise(SessionRecord s, GameProfile? p = null, AdaptiveProposal? prev = null, DateTimeOffset? accepted = null,
        string display = "3840x2160 @ 60 Hz", string? version = "1") =>
        AdaptiveAdvisor.Advise(s, Adapter.Settings, Adapter.ReadCurrent(), p ?? new GameProfile(), display, version, null, prev, accepted);

    [Fact]
    public void Short_sessions_never_produce_a_proposal()
    {
        var r = Advise(Session(99, minutes: 4));
        Assert.Null(r.Proposal);
        Assert.Contains("5 minutes", r.Explanation);
    }

    [Fact]
    public void High_gpu_lowers_one_expensive_setting_by_one_step()
    {
        var r = Advise(Session(97));
        var p = Assert.IsType<AdaptiveProposal>(r.Proposal);
        var (id, value) = Assert.Single(p.Changes);
        Assert.Equal("sg.GlobalIlluminationQuality", id); // fixture GI = 1 (Medium); shadows already Low
        Assert.Equal("0", value);
        Assert.Contains(p.Evidence, e => e.Contains("Not measured"));
        Assert.Contains("not a guaranteed gain", p.Uncertainty);
    }

    [Fact]
    public void Custom_choices_are_never_overridden()
    {
        var profile = new GameProfile();
        profile.CustomOverrides["sg.GlobalIlluminationQuality"] = "1";
        var p = Advise(Session(97), profile).Proposal!;
        Assert.DoesNotContain("sg.GlobalIlluminationQuality", p.Changes.Keys);
    }

    [Fact]
    public void Changed_display_version_or_budget_makes_the_session_stale()
    {
        Assert.Null(Advise(Session(97), display: "2560x1440 @ 144 Hz").Proposal);
        Assert.Null(Advise(Session(97), version: "2").Proposal);
        Assert.Null(Advise(Session(97, gpuBudget: 50)).Proposal);
    }

    [Fact]
    public void Cooldown_waits_for_a_session_after_the_last_accepted_change()
    {
        var s = Session(97);
        Assert.Null(Advise(s, accepted: DateTimeOffset.Now.AddMinutes(-5)).Proposal);
        Assert.NotNull(Advise(s, accepted: DateTimeOffset.Now.AddDays(-1)).Proposal);
    }

    [Fact]
    public void A_setting_just_changed_by_the_previous_proposal_is_not_moved_again()
    {
        var prev = new AdaptiveProposal("g", "s0", DateTimeOffset.Now.AddDays(-1), new() { ["sg.GlobalIlluminationQuality"] = "1" }, [], "", "");
        var p = Advise(Session(97), prev: prev).Proposal!;
        Assert.DoesNotContain("sg.GlobalIlluminationQuality", p.Changes.Keys);
    }

    [Fact]
    public void Missing_metrics_give_no_proposal_and_no_guess()
    {
        var r = Advise(Session(null, cpu: null));
        Assert.Null(r.Proposal);
        Assert.Contains("did not provide usage data", r.Explanation);
    }

    [Fact]
    public void Headroom_raises_quality_one_step()
    {
        var p = Advise(Session(20)).Proposal!;
        var (id, value) = Assert.Single(p.Changes);
        var def = Adapter.Settings.Single(s => s.Id == id);
        var cur = Adapter.ReadCurrent()[id];
        Assert.Equal(def.Options.ToList().FindIndex(o => o.Value == cur) + 1, def.Options.ToList().FindIndex(o => o.Value == value));
    }

    [Fact]
    public void Session_aggregates_ignore_missing_values()
    {
        var now = DateTimeOffset.Now;
        var samples = new List<MetricSample>
        {
            new(now, 10, 20, 100, 1000, null, null),
            new(now, 30, 40, 300, 900, 50, 60),
        };
        var r = SessionRecord.From("g", "G", now.AddMinutes(-6), now, samples, new GameProfile(), "m", Tri.Yes, "1", null, 1000);
        Assert.Equal(20, r.GameCpuAvg);
        Assert.Equal(50, r.GameGpuAvg);
        Assert.Equal(300, r.GameRamMax);
        Assert.True(r.LongEnough);
    }

    [Fact]
    public void Store_respects_retention_and_delete()
    {
        using var t = new TempDir();
        var store = new SessionStore(new AppPaths(t.Path));
        var old = Session(50) with { Id = "old", Start = DateTimeOffset.Now.AddDays(-40), End = DateTimeOffset.Now.AddDays(-40) };
        store.Add(old, 30);
        store.Add(Session(50) with { Id = "new" }, 30);
        Assert.Equal(["new"], store.Sessions().Select(s => s.Id));
        store.SetProposal("g", new AdaptiveProposal("g", "new", DateTimeOffset.Now, new() { ["a"] = "1" }, [], "", ""));
        store.DeleteAll();
        Assert.Empty(store.Sessions());
        Assert.Empty(store.Proposals());
    }

    [Fact]
    public void Monitor_only_reads_and_collects_samples()
    {
        // The monitor has no adapter or file access at all; it can only observe. Use this test process as the "game".
        var self = Process.GetCurrentProcess();
        var game = new GameInstallation("t", "Test", Path.GetDirectoryName(self.MainModule!.FileName)!, "Test");
        using var m = new SessionMonitor(game, [self.ProcessName], TimeSpan.FromMilliseconds(300));
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (m.Samples.Count < 2 && DateTime.UtcNow < deadline) Thread.Sleep(200);
        Assert.True(m.Samples.Count >= 2);
        Assert.Contains(m.Samples, s => s.GameRamBytes > 0);
        Assert.DoesNotContain(typeof(SessionMonitor).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance),
            f => typeof(IGameAdapter).IsAssignableFrom(f.FieldType));
    }
}

public class V2MiscTests
{
    [Fact]
    public void Battery_caps_frame_rate_at_60_and_says_why()
    {
        var display = TestData.Display(3840, 2160, 144);
        var sys = TestData.System(display) with { Power = new PowerInfo(Tri.No, Tri.Yes, 50) };
        var adapter = new SatisfactoryAdapter(TestData.Fixture("satisfactory-GameUserSettings.ini"));
        var r = new RuleBasedRecommendationEngine().Recommend(new RecommendationInput(TestData.Game(), adapter.Settings, adapter.ReadCurrent(),
            new GameProfile(), new PersonalPreferences(), sys, display));
        Assert.Equal("60.000000", r.Items.Single(i => i.Setting.Id == "FrameRateLimit").Proposed);
        Assert.Contains(r.Warnings, w => w.Contains("battery"));
    }

    [Fact]
    public void Upscalers_are_detected_from_shipped_files_and_matched_to_the_gpu()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.File(@"a\b\c\d\e\f\g"));
        File.WriteAllText(t.File("nvngx_dlss.dll"), "");
        File.WriteAllText(t.File("nvngx_dlssg.dll"), "");
        File.WriteAllText(t.File(@"a\b\c\d\e\f\g\amd_fidelityfx_upscaler_dx12.dll"), "");
        var found = UpscalerDetector.Detect(t.Path);
        Assert.True(found.Dlss && found.DlssFrameGen && found.Fsr && !found.Xess);
        var rtx3060 = new GpuInfo("NVIDIA GeForce RTX 3060 Ti", 8L << 30, "1", Tri.No);
        var rtx4070 = new GpuInfo("NVIDIA GeForce RTX 4070", 12L << 30, "1", Tri.No);
        var radeon = new GpuInfo("AMD Radeon RX 7800 XT", 16L << 30, "1", Tri.No);
        Assert.Equal(["DLSS", "FSR"], UpscalerDetector.Usable(found, rtx3060));
        Assert.Contains("DLSS Frame Generation", UpscalerDetector.Usable(found, rtx4070));
        Assert.Equal(["FSR"], UpscalerDetector.Usable(found, radeon));
    }

    [Fact]
    public void Steam_build_id_is_read_as_the_game_version()
    {
        using var t = new TempDir();
        var root = t.File("Steam");
        Directory.CreateDirectory(Path.Combine(root, "steamapps", "common", "Valheim"));
        File.WriteAllText(Path.Combine(root, "steamapps", "common", "Valheim", "valheim.exe"), "x");
        File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_892970.acf"),
            "\"AppState\" { \"appid\" \"892970\" \"name\" \"Valheim\" \"installdir\" \"Valheim\" \"buildid\" \"20123456\" }");
        var g = Assert.Single(new SteamProvider(root).Discover(new DiscoveryContext([], [])));
        Assert.Equal("20123456", g.Version);
    }

    [Fact]
    public void Old_state_files_load_with_safe_defaults()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        paths.Ensure();
        File.WriteAllText(paths.StateFile, """{ "SchemaVersion": 1, "Preferences": { "Global": { "motion-blur": "AlwaysOff" } } }""");
        var s = new AppStateStore(paths).Load();
        Assert.False(s.Cleanup.AutomaticEnabled);
        Assert.Equal(CleanupMode.ObserveOnly, s.Cleanup.Mode);
        Assert.False(s.Adaptive.Enabled);
        Assert.Equal(30, s.Adaptive.RetentionDays);
        Assert.Equal(EffectChoice.AlwaysOff, s.Preferences.GlobalChoice("motion-blur"));
    }
}
