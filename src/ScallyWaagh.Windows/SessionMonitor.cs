using System.Diagnostics;
using System.Runtime.InteropServices;
using ScallyWaagh.Core;

namespace ScallyWaagh.Windows;

/// <summary>
/// Read-only gameplay monitor (PRD FR-05A). It only reads process times, memory and GPU counters. It has no access to
/// adapters or config files, so it cannot change game settings while a game runs.
/// </summary>
public sealed class SessionMonitor : IDisposable
{
    readonly GameInstallation _game;
    readonly IReadOnlyList<string> _processNames;
    readonly List<MetricSample> _samples = [];
    readonly Timer _timer;
    readonly object _gate = new();
    Dictionary<int, TimeSpan> _lastCpu = [];
    long _lastIdle, _lastKernel, _lastUser;
    DateTime _lastAt = DateTime.UtcNow;

    public DateTimeOffset Start { get; } = DateTimeOffset.Now;
    public GameInstallation Game => _game;

    public SessionMonitor(GameInstallation game, IReadOnlyList<string> processNames, TimeSpan? interval = null)
    {
        _game = game;
        _processNames = processNames;
        GetSystemTimes(out _lastIdle, out _lastKernel, out _lastUser);
        _timer = new Timer(_ => Sample(), null, TimeSpan.FromSeconds(5), interval ?? TimeSpan.FromSeconds(10));
    }

    public IReadOnlyList<MetricSample> Samples { get { lock (_gate) return _samples.ToList(); } }

    void Sample()
    {
        try
        {
            var install = GameInstallation.NormalizePath(_game.InstallPath) + "\\";
            var names = new HashSet<string>(_processNames, StringComparer.OrdinalIgnoreCase);
            if (_game.ExecutablePath is not null) names.Add(Path.GetFileNameWithoutExtension(_game.ExecutablePath));

            var pids = new List<int>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    var path = ProcessMonitor.ImagePath(p.Id);
                    if (names.Contains(p.ProcessName) || (path is not null && GameInstallation.NormalizePath(path).StartsWith(install, StringComparison.Ordinal)))
                        pids.Add(p.Id);
                }
            }

            var now = DateTime.UtcNow;
            var elapsedMs = (now - _lastAt).TotalMilliseconds;
            double cpuMs = 0; long ram = 0; bool anyCpu = false;
            var newCpu = new Dictionary<int, TimeSpan>();
            foreach (var pid in pids)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    var t = p.TotalProcessorTime;
                    newCpu[pid] = t;
                    if (_lastCpu.TryGetValue(pid, out var prev)) { cpuMs += (t - prev).TotalMilliseconds; anyCpu = true; }
                    ram += p.WorkingSet64;
                }
                catch { }
            }
            _lastCpu = newCpu;
            _lastAt = now;

            double? sysCpu = null;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var total = (kernel - _lastKernel) + (user - _lastUser);
                if (total > 0) sysCpu = Math.Round(100.0 * (total - (idle - _lastIdle)) / total, 1);
                _lastIdle = idle; _lastKernel = kernel; _lastUser = user;
            }

            var gpu = GpuUsage.PerProcess(300);
            double? gameGpu = gpu.Count == 0 ? null : Math.Min(100, pids.Sum(pid => gpu.GetValueOrDefault(pid)));
            double? totalGpu = gpu.Count == 0 ? null : Math.Min(100, gpu.Values.Sum());

            var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
            long? avail = Native.GlobalMemoryStatusEx(ref mem) ? (long)mem.ullAvailPhys : null;

            var sample = new MetricSample(DateTimeOffset.Now,
                anyCpu && elapsedMs > 0 ? Math.Round(cpuMs / (elapsedMs * Environment.ProcessorCount) * 100, 1) : null,
                sysCpu, pids.Count == 0 ? null : ram, avail, gameGpu, totalGpu);
            lock (_gate) _samples.Add(sample);
        }
        catch (Exception ex) { Log.Error("Session sample", ex); }
    }

    public void Dispose() => _timer.Dispose();

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
