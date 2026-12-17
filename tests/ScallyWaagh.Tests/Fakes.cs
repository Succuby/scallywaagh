using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;

namespace ScallyWaagh.Tests;

public sealed class FakeProcesses : IProcessMonitor
{
    public bool Running { get; set; }
    public int Calls { get; private set; }
    public bool IsRunning(GameInstallation game, IReadOnlyList<string> knownProcessNames) { Calls++; return Running; }
}

public sealed class FakeRegistry : IRegistryValues
{
    public Dictionary<string, int> Values { get; } = [];
    public bool KeyExists => true;
    public int? GetDword(string name) => Values.TryGetValue(name, out var v) ? v : null;
    public void SetDword(string name, int value) => Values[name] = value;
    public void Delete(string name) => Values.Remove(name);
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scallywaagh-tests", Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public static class TestData
{
    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static GameInstallation Game(string name = "Satisfactory", string id = "526870") =>
        new(GameInstallation.MakeId("steam", $@"C:\Games\{name}"), name, $@"C:\Games\{name}", "Steam", null, null, id);

    public static DisplayInfo Display(int w, int h, int hz, params int[] otherRates) => new(
        @"\\.\DISPLAY1", "Test monitor", "GPU", true, new DisplayMode(w, h, hz), new DisplayMode(3840, 2160, 60),
        new[] { hz }.Concat(otherRates).Select(r => new DisplayMode(w, h, r)).ToList(), 100, Tri.Unknown, Tri.Unknown, null, "Landscape");

    public static SystemSnapshot System(DisplayInfo display, long vram = 8L << 30) => new(
        DateTimeOffset.Now, new CpuInfo("CPU", 8, 16), [new GpuInfo("GPU", vram, "1", Tri.No)], new MemoryInfo(32L << 30, 16L << 30),
        new OsInfo("Windows 11", "24H2", 26100), new PowerInfo(Tri.Yes, Tri.No, null), [display], [], []);

    public static FakeRegistry ValheimRegistry()
    {
        var r = new FakeRegistry();
        foreach (var s in new ValheimAdapter(r).Settings) r.Values[s.Id] = 1;
        r.Values["ShadowQuality_h2692908302"] = 2;
        r.Values["FPSLimit_h2286199605"] = 361;
        r.Values["Quality_m_motionBlur_h109877010"] = 1;
        r.Values["Balanced_m_motionBlur_h2221334077"] = 1;
        r.Values["GraphicsQualityMode_h1143830910"] = 100;
        return r;
    }
}
