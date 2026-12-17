using System.Runtime.InteropServices;
using ScallyWaagh.Core;
using static ScallyWaagh.Windows.Native;

namespace ScallyWaagh.Windows;

/// <summary>Read-only display detection: GDI modes plus QueryDisplayConfig for names, preferred mode and HDR.</summary>
public static class DisplayProbe
{
    sealed record TargetFacts(string? FriendlyName, DisplayMode? Preferred, Tri HdrSupported, Tri HdrEnabled, int? Bits);

    public static List<DisplayInfo> Scan(List<string> warnings)
    {
        var targets = new Dictionary<string, TargetFacts>(StringComparer.OrdinalIgnoreCase);
        try { targets = QueryTargets(); }
        catch (Exception ex) { warnings.Add($"Display details (names/HDR) unavailable: {ex.Message}"); }

        var dpi = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try { dpi = QueryScale(); } catch { /* scale stays unknown */ }

        var result = new List<DisplayInfo>();
        for (uint i = 0; ; i++)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

            DisplayMode? current = null;
            string? orientation = null;
            int? bitsPerPel = null;
            var dm = NewDevMode();
            if (EnumDisplaySettingsEx(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref dm, 0))
            {
                current = new DisplayMode(dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency);
                orientation = dm.dmDisplayOrientation switch { 0 => "Landscape", 1 => "Portrait", 2 => "Landscape (flipped)", 3 => "Portrait (flipped)", _ => null };
                bitsPerPel = dm.dmBitsPerPel;
            }

            var modes = new HashSet<DisplayMode>();
            for (int m = 0; m < 4000; m++)
            {
                var mode = NewDevMode();
                if (!EnumDisplaySettingsEx(dd.DeviceName, m, ref mode, 0)) break;
                if (mode.dmPelsWidth > 0 && mode.dmDisplayFrequency > 1)
                    modes.Add(new DisplayMode(mode.dmPelsWidth, mode.dmPelsHeight, mode.dmDisplayFrequency));
            }

            targets.TryGetValue(dd.DeviceName, out var t);
            dpi.TryGetValue(dd.DeviceName, out var scale);
            result.Add(new DisplayInfo(
                dd.DeviceName,
                string.IsNullOrWhiteSpace(t?.FriendlyName) ? null : t!.FriendlyName,
                dd.DeviceString,
                (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
                current,
                t?.Preferred,
                modes.OrderByDescending(x => x.Width * x.Height).ThenByDescending(x => x.RefreshHz).ToList(),
                scale == 0 ? null : scale,
                t?.HdrSupported ?? Tri.Unknown,
                t?.HdrEnabled ?? Tri.Unknown,
                t?.Bits ?? (bitsPerPel is int b ? b / 3 : null),
                orientation));
        }
        if (result.Count == 0) warnings.Add("No active displays reported by Windows.");
        return result;
    }

    static DEVMODE NewDevMode() => new() { dmDeviceName = "", dmFormName = "", dmSize = (short)Marshal.SizeOf<DEVMODE>() };

    static Dictionary<string, TargetFacts> QueryTargets()
    {
        var map = new Dictionary<string, TargetFacts>(StringComparer.OrdinalIgnoreCase);
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return map;
        var paths = new DISPLAYCONFIG_PATH_INFO[np];
        var modes = new DISPLAYCONFIG_MODE_INFO[nm];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return map;

        foreach (var p in paths.Take((int)np))
        {
            var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new() { type = GET_SOURCE_NAME, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(), adapterId = p.sourceInfo.adapterId, id = p.sourceInfo.id },
                viewGdiDeviceName = ""
            };
            if (DisplayConfigGetDeviceInfo(ref src) != 0) continue;

            string? friendly = null;
            var tn = new DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new() { type = GET_TARGET_NAME, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(), adapterId = p.targetInfo.adapterId, id = p.targetInfo.id },
                monitorFriendlyDeviceName = "", monitorDevicePath = ""
            };
            if (DisplayConfigGetDeviceInfo(ref tn) == 0) friendly = tn.monitorFriendlyDeviceName;

            DisplayMode? preferred = null;
            var pm = new DISPLAYCONFIG_TARGET_PREFERRED_MODE
            {
                header = new() { type = GET_TARGET_PREFERRED_MODE, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_PREFERRED_MODE>(), adapterId = p.targetInfo.adapterId, id = p.targetInfo.id }
            };
            if (DisplayConfigGetDeviceInfo(ref pm) == 0 && pm.width > 0)
            {
                var v = pm.targetMode.vSyncFreq;
                int hz = v.Denominator == 0 ? 0 : (int)Math.Round((double)v.Numerator / v.Denominator);
                preferred = new DisplayMode((int)pm.width, (int)pm.height, hz);
            }

            Tri sup = Tri.Unknown, en = Tri.Unknown;
            int? bits = null;
            var ac = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
            {
                header = new() { type = GET_ADVANCED_COLOR_INFO, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(), adapterId = p.targetInfo.adapterId, id = p.targetInfo.id }
            };
            if (DisplayConfigGetDeviceInfo(ref ac) == 0)
            {
                sup = (ac.value & 0x1) != 0 ? Tri.Yes : Tri.No;
                en = (ac.value & 0x2) != 0 ? Tri.Yes : Tri.No;
                if (ac.bitsPerColorChannel > 0) bits = ac.bitsPerColorChannel;
            }

            map[src.viewGdiDeviceName] = new TargetFacts(friendly, preferred, sup, en, bits);
        }
        return map;
    }

    static Dictionary<string, int> QueryScale()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
            if (GetMonitorInfo(h, ref mi) && GetDpiForMonitor(h, 0, out var x, out _) == 0)
                map[mi.szDevice] = (int)Math.Round(x / 96.0 * 100);
            return true;
        }, IntPtr.Zero);
        return map;
    }
}
