using ScallyWaagh.Core;
using ScallyWaagh.Discovery;
using ScallyWaagh.GameAdapters;
using ScallyWaagh.Windows;

// Read-only diagnostic: prints the hardware scan, every discovered game and what each adapter reads. Writes nothing.
var snap = new WindowsSystemProbe().Scan();
Console.WriteLine($"Scanned {snap.ScannedAt:g}");
Console.WriteLine($"CPU  {Format.Or(snap.Cpu.Name)} | cores {Format.Or(snap.Cpu.Cores)} | threads {Format.Or(snap.Cpu.LogicalProcessors)}");
foreach (var g in snap.Gpus) Console.WriteLine($"GPU  {Format.Or(g.Name)} | VRAM {Format.Bytes(g.DedicatedVramBytes)} | driver {Format.Or(g.DriverVersion)} | integrated {Format.Tri(g.IsIntegrated)}");
Console.WriteLine($"RAM  {Format.Bytes(snap.Memory.TotalBytes)} (free {Format.Bytes(snap.Memory.AvailableBytes)})");
Console.WriteLine($"OS   {Format.Or(snap.Os.ProductName)} {snap.Os.DisplayVersion} build {snap.Os.Build}");
Console.WriteLine($"Power on AC {Format.Tri(snap.Power.OnAc)} | battery {Format.Tri(snap.Power.HasBattery)}");
foreach (var d in snap.Displays)
    Console.WriteLine($"DISP {d.Title} primary={d.IsPrimary} current={d.Current} preferred={d.Preferred?.ToString() ?? "Unknown"} scale={Format.Or(d.ScalePercent, "%")} HDR sup={Format.Tri(d.HdrSupported)} on={Format.Tri(d.HdrEnabled)} bpc={Format.Or(d.BitsPerColor)} modes={d.Modes.Count} refresh@current=[{string.Join(",", d.RefreshRatesAtCurrentResolution)}]");
foreach (var w in snap.Warnings) Console.WriteLine($"WARN {w}");

var result = DiscoveryService.CreateDefault().Discover(new DiscoveryContext([], []));
Console.WriteLine($"\n{result.Games.Count} games");
var registry = AdapterRegistry.CreateDefault();
var procs = new ProcessMonitor();
foreach (var g in result.Games)
{
    var a = registry.Resolve(g);
    var hint = a is null ? ConfigLocator.Find(g) : null;
    var running = procs.IsRunning(g, a?.ProcessNames ?? []);
    Console.WriteLine($"- {g.Name} [{g.Source}] {(running ? "RUNNING" : "closed")} adapter={a?.AdapterId ?? "-"} cover={(g.CoverImagePath is null ? "no" : "yes")} {(hint is null ? "" : $"{hint.Engine}: {Log.Redact(hint.Location)}")}");
    Console.WriteLine($"    {Log.Redact(g.InstallPath)} | exe {Path.GetFileName(g.ExecutablePath ?? "?")}");
    if (a is null) continue;
    var probe = a.Probe();
    Console.WriteLine($"    probe: {probe.ConfigFound} {probe.Message}");
    if (!probe.ConfigFound) continue;
    foreach (var (k, v) in a.ReadCurrent())
        Console.WriteLine($"      {a.Settings.First(s => s.Id == k).Label} = {a.Settings.First(s => s.Id == k).LabelFor(v)}");
}
foreach (var w in result.Warnings) Console.WriteLine($"WARN {w}");
