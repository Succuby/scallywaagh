namespace ScallyWaagh.Core;

/// <summary>Three-state answer used wherever Windows may not tell us. Unknown is never shown as Supported.</summary>
public enum Tri { Unknown, Yes, No }

public sealed record DisplayMode(int Width, int Height, int RefreshHz)
{
    public override string ToString() => $"{Width}x{Height} @ {RefreshHz} Hz";
    public string Resolution => $"{Width}x{Height}";
}

public sealed record CpuInfo(string? Name, int? Cores, int? LogicalProcessors);

public sealed record GpuInfo(string? Name, long? DedicatedVramBytes, string? DriverVersion, Tri IsIntegrated);

public sealed record MemoryInfo(long? TotalBytes, long? AvailableBytes);

public sealed record OsInfo(string? ProductName, string? DisplayVersion, int? Build);

public sealed record PowerInfo(Tri OnAc, Tri HasBattery, int? BatteryPercent);

public sealed record DriveFact(string Name, long? FreeBytes, long? TotalBytes, string? Kind);

public sealed record DisplayInfo(
    string DeviceName,
    string? FriendlyName,
    string? AdapterName,
    bool IsPrimary,
    DisplayMode? Current,
    DisplayMode? Preferred,
    IReadOnlyList<DisplayMode> Modes,
    int? ScalePercent,
    Tri HdrSupported,
    Tri HdrEnabled,
    int? BitsPerColor,
    string? Orientation)
{
    public string Title => string.IsNullOrWhiteSpace(FriendlyName) ? DeviceName : $"{FriendlyName} ({DeviceName.Replace(@"\\.\", "")})";

    /// <summary>Refresh rates available at the current desktop resolution (observed, not speculated).</summary>
    public IReadOnlyList<int> RefreshRatesAtCurrentResolution =>
        Current is null ? [] : Modes.Where(m => m.Width == Current.Width && m.Height == Current.Height)
            .Select(m => m.RefreshHz).Distinct().OrderBy(r => r).ToList();
}

public sealed record SystemSnapshot(
    DateTimeOffset ScannedAt,
    CpuInfo Cpu,
    IReadOnlyList<GpuInfo> Gpus,
    MemoryInfo Memory,
    OsInfo Os,
    PowerInfo Power,
    IReadOnlyList<DisplayInfo> Displays,
    IReadOnlyList<DriveFact> Drives,
    IReadOnlyList<string> Warnings)
{
    public GpuInfo? PrimaryGpu =>
        Gpus.OrderByDescending(g => g.IsIntegrated == Tri.No).ThenByDescending(g => g.DedicatedVramBytes ?? 0).FirstOrDefault();

    public DisplayInfo? PrimaryDisplay => Displays.FirstOrDefault(d => d.IsPrimary) ?? Displays.FirstOrDefault();

    public static SystemSnapshot Empty(string warning) => new(
        DateTimeOffset.Now, new CpuInfo(null, null, null), [], new MemoryInfo(null, null),
        new OsInfo(null, null, null), new PowerInfo(Tri.Unknown, Tri.Unknown, null), [], [], [warning]);
}

public interface ISystemProbe
{
    SystemSnapshot Scan();
}

public static class Format
{
    public static string Bytes(long? bytes)
    {
        if (bytes is null) return "Unknown";
        double b = bytes.Value;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
        return $"{b:0.#} {units[i]}";
    }

    public static string Or(string? value) => string.IsNullOrWhiteSpace(value) ? "Unknown" : value;
    public static string Or(int? value, string suffix = "") => value is null ? "Unknown" : $"{value}{suffix}";
    public static string Tri(Tri t) => t switch { Core.Tri.Yes => "Yes", Core.Tri.No => "No", _ => "Unknown" };
}
