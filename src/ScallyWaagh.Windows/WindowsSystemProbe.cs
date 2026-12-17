using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using ScallyWaagh.Core;
using static ScallyWaagh.Windows.Native;

namespace ScallyWaagh.Windows;

/// <summary>Read-only hardware/OS inventory. Every probe is isolated so one failure never stops the scan.</summary>
public sealed class WindowsSystemProbe : ISystemProbe
{
    public SystemSnapshot Scan()
    {
        var warnings = new List<string>();
        var cpu = Try(ReadCpu, new CpuInfo(null, Environment.ProcessorCount, Environment.ProcessorCount), "CPU", warnings);
        var gpus = Try(ReadGpus, [], "GPU", warnings);
        var mem = Try(ReadMemory, new MemoryInfo(null, null), "Memory", warnings);
        var os = Try(ReadOs, new OsInfo(null, null, Environment.OSVersion.Version.Build), "Windows version", warnings);
        var power = Try(ReadPower, new PowerInfo(Tri.Unknown, Tri.Unknown, null), "Power", warnings);
        var displays = Try(() => DisplayProbe.Scan(warnings), [], "Displays", warnings);
        var drives = Try(ReadDrives, [], "Drives", warnings);
        return new SystemSnapshot(DateTimeOffset.Now, cpu, gpus, mem, os, power, displays, drives, warnings);
    }

    static T Try<T>(Func<T> f, T fallback, string what, List<string> warnings)
    {
        try { return f(); }
        catch (Exception ex)
        {
            warnings.Add($"{what} could not be read ({ex.GetType().Name}); shown as Unknown.");
            Log.Error($"Probe {what}", ex);
            return fallback;
        }
    }

    static CpuInfo ReadCpu()
    {
        string? name = null; int? cores = null; int? logical = null;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (var o in s.Get())
            {
                name ??= (o["Name"] as string)?.Trim();
                cores = (cores ?? 0) + Convert.ToInt32(o["NumberOfCores"] ?? 0);
                logical = (logical ?? 0) + Convert.ToInt32(o["NumberOfLogicalProcessors"] ?? 0);
            }
        }
        catch { /* WMI missing: fall back below */ }
        name ??= Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string;
        logical ??= Environment.ProcessorCount;
        return new CpuInfo(name?.Trim(), cores == 0 ? null : cores, logical);
    }

    static List<GpuInfo> ReadGpus()
    {
        // Display-class driver keys hold 64-bit VRAM sizes; WMI AdapterRAM is capped at 4 GB so it is only a fallback.
        var list = new List<GpuInfo>();
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (cls is not null)
        {
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is not string desc) continue;
                long? vram = k.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                    byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                    int i => (uint)i,
                    _ => null
                };
                if (vram is null && k.GetValue("HardwareInformation.MemorySize") is object ms)
                    vram = ms switch { int i => (uint)i, byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0), _ => null };
                if (desc.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || desc.Contains("Remote", StringComparison.OrdinalIgnoreCase)) continue;
                if (list.Any(g => g.Name == desc && g.DedicatedVramBytes == vram)) continue;
                list.Add(new GpuInfo(desc, vram, k.GetValue("DriverVersion") as string, IsIntegrated(desc, vram)));
            }
        }
        if (list.Count == 0)
        {
            using var s = new ManagementObjectSearcher("SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController");
            foreach (var o in s.Get())
            {
                var n = o["Name"] as string;
                long? ram = o["AdapterRAM"] is null ? null : Convert.ToInt64(o["AdapterRAM"]);
                list.Add(new GpuInfo(n, ram, o["DriverVersion"] as string, IsIntegrated(n ?? "", ram)));
            }
        }
        return list;
    }

    static Tri IsIntegrated(string name, long? vram)
    {
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !name.Contains("Arc", StringComparison.OrdinalIgnoreCase)) return Tri.Yes;
        if (name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) || name.Contains("Vega", StringComparison.OrdinalIgnoreCase)) return Tri.Yes;
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase) || name.Contains("Arc", StringComparison.OrdinalIgnoreCase)) return Tri.No;
        return vram >= 2L * 1024 * 1024 * 1024 ? Tri.No : Tri.Unknown;
    }

    static MemoryInfo ReadMemory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? new MemoryInfo((long)m.ullTotalPhys, (long)m.ullAvailPhys) : new MemoryInfo(null, null);
    }

    static OsInfo ReadOs()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var product = k?.GetValue("ProductName") as string;
        var display = k?.GetValue("DisplayVersion") as string;
        int? build = int.TryParse(k?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        // Windows 11 still reports "Windows 10" in ProductName; the build number is authoritative.
        if (product is not null && build >= 22000) product = product.Replace("Windows 10", "Windows 11");
        return new OsInfo(product, display, build);
    }

    static PowerInfo ReadPower()
    {
        if (!GetSystemPowerStatus(out var s)) return new PowerInfo(Tri.Unknown, Tri.Unknown, null);
        var onAc = s.ACLineStatus switch { 1 => Tri.Yes, 0 => Tri.No, _ => Tri.Unknown };
        var hasBattery = s.BatteryFlag == 128 ? Tri.No : s.BatteryFlag == 255 ? Tri.Unknown : Tri.Yes;
        int? pct = s.BatteryLifePercent <= 100 && hasBattery == Tri.Yes ? s.BatteryLifePercent : null;
        return new PowerInfo(onAc, hasBattery, pct);
    }

    static List<DriveFact> ReadDrives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new DriveFact(d.Name, d.AvailableFreeSpace, d.TotalSize, null)).ToList();
}
