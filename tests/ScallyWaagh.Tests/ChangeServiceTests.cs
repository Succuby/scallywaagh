using ScallyWaagh.Changes;
using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;

namespace ScallyWaagh.Tests;

public class ChangeServiceTests
{
    sealed class Ctx : IDisposable
    {
        public TempDir Dir = new();
        public FakeProcesses Processes = new();
        public string Config;
        public SatisfactoryAdapter Adapter;
        public ChangeService Service;
        public HistoryRepository History;
        public GameInstallation Game = TestData.Game();

        public Ctx()
        {
            Config = Dir.File("GameUserSettings.ini");
            File.Copy(TestData.Fixture("satisfactory-GameUserSettings.ini"), Config);
            Adapter = new SatisfactoryAdapter(Config);
            var paths = new AppPaths(Dir.File("app"));
            paths.Ensure();
            History = new HistoryRepository(paths);
            Service = new ChangeService(paths, History, Processes);
        }

        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void Running_game_blocks_every_write()
    {
        using var c = new Ctx();
        var original = File.ReadAllBytes(c.Config);
        c.Processes.Running = true;
        var r = c.Service.Apply(c.Game, c.Adapter, new Dictionary<string, string> { ["bUseVSync"] = "True" });
        Assert.False(r.Success);
        Assert.Contains("running", r.Message);
        Assert.Equal(original, File.ReadAllBytes(c.Config));
        Assert.Empty(c.History.Load());
    }

    [Fact]
    public void Invalid_or_unknown_values_are_refused_before_any_write()
    {
        using var c = new Ctx();
        var original = File.ReadAllBytes(c.Config);
        Assert.False(c.Service.Apply(c.Game, c.Adapter, new Dictionary<string, string> { ["sg.ShadowQuality"] = "9" }).Success);
        Assert.False(c.Service.Apply(c.Game, c.Adapter, new Dictionary<string, string> { ["r.MotionBlurQuality"] = "0" }).Success);
        Assert.Equal(original, File.ReadAllBytes(c.Config));
    }

    [Fact]
    public void Apply_then_revert_restores_original_bytes()
    {
        using var c = new Ctx();
        var original = File.ReadAllBytes(c.Config);
        var r = c.Service.Apply(c.Game, c.Adapter, new Dictionary<string, string> { ["sg.ShadowQuality"] = "3", ["bUseVSync"] = "True" });
        Assert.True(r.Success, r.Message);
        Assert.NotEqual(original, File.ReadAllBytes(c.Config));
        Assert.True(File.Exists(r.Record!.Backup.BackupFile));

        var back = c.Service.Restore(c.Game, c.Adapter, r.Record);
        Assert.True(back.Success, back.Message);
        Assert.Equal(original, File.ReadAllBytes(c.Config));
        Assert.Equal(ChangeStatus.Restored, c.History.Load().Single().Status);
    }

    [Fact]
    public void External_edits_require_confirmation_before_revert()
    {
        using var c = new Ctx();
        var r = c.Service.Apply(c.Game, c.Adapter, new Dictionary<string, string> { ["bUseVSync"] = "True" });
        File.AppendAllText(c.Config, "; changed by the game\r\n");
        var back = c.Service.Restore(c.Game, c.Adapter, r.Record!);
        Assert.False(back.Success);
        Assert.True(back.NeedsConfirmation);
        Assert.True(c.Service.Restore(c.Game, c.Adapter, r.Record!, force: true).Success);
    }

    sealed class FailingAdapter(SatisfactoryAdapter inner) : IGameAdapter
    {
        public string AdapterId => inner.AdapterId;
        public string AdapterVersion => inner.AdapterVersion;
        public string GameName => inner.GameName;
        public string VerifiedAgainst => inner.VerifiedAgainst;
        public IReadOnlyList<string> ProcessNames => inner.ProcessNames;
        public IReadOnlyList<SettingDefinition> Settings => inner.Settings;
        public IReadOnlyList<string> Notes => inner.Notes;
        public bool Matches(GameInstallation game) => true;
        public AdapterProbe Probe() => inner.Probe();
        public IReadOnlyDictionary<string, string?> ReadCurrent() => inner.ReadCurrent();
        public AdapterBackup CreateBackup(string f) => inner.CreateBackup(f);
        public void Write(IReadOnlyDictionary<string, string> changes)
        {
            inner.Write(changes); // partial write happened...
            throw new IOException("disk full (injected)");
        }
        public void Restore(AdapterBackup b) => inner.Restore(b);
        public string CurrentFingerprint() => inner.CurrentFingerprint();
    }

    [Fact]
    public void Injected_write_failure_rolls_back_to_the_backup()
    {
        using var c = new Ctx();
        var original = File.ReadAllBytes(c.Config);
        var r = c.Service.Apply(c.Game, new FailingAdapter(c.Adapter), new Dictionary<string, string> { ["sg.ShadowQuality"] = "3" });
        Assert.False(r.Success);
        Assert.Contains("restored", r.Message);
        Assert.Equal(original, File.ReadAllBytes(c.Config));
        Assert.Equal(ChangeStatus.RolledBack, c.History.Load().Single().Status);
    }
}
