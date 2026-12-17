using Microsoft.Win32;
using ScallyWaagh.Core;

namespace ScallyWaagh.Windows;

/// <summary>Reads Windows gaming-related settings (read-only). Every check explains itself and links to the Settings page to change it.</summary>
public sealed class WindowsGamingProbe : IWindowsGamingProbe
{
    static readonly Dictionary<string, string> PowerPlans = new(StringComparer.OrdinalIgnoreCase)
    {
        ["381b4222-f694-41f0-9685-ff5bb260df2e"] = "Balanced",
        ["8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"] = "High performance",
        ["a1841308-3541-4fab-bc81-f71556f20b4a"] = "Power saver",
        ["e9a42b02-d5df-448d-aa00-03f14749eb61"] = "Ultimate Performance",
    };

    public IReadOnlyList<WindowsCheck> Check(SystemSnapshot snapshot)
    {
        var list = new List<WindowsCheck>();
        void Try(Func<WindowsCheck?> f) { try { if (f() is { } c) list.Add(c); } catch (Exception ex) { Log.Error("Windows check", ex); } }

        Try(() =>
        {
            var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", null);
            bool on = v is null || (v is int i && i != 0);
            return new WindowsCheck("Game Mode", on ? "On" : "Off", on ? CheckStatus.Good : CheckStatus.Advice,
                "Game Mode tells Windows to favour the game and pause some background work like Windows Update installs while you play.",
                on ? null : "Open Settings > Gaming > Game Mode and turn it on.", "ms-settings:gaming-gamemode");
        });

        Try(() =>
        {
            var v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null) as int?;
            var value = v switch { 2 => "On", 1 => "Off", _ => "Unknown" };
            return new WindowsCheck("Hardware-accelerated GPU scheduling", value, v == 2 ? CheckStatus.Good : v == 1 ? CheckStatus.Info : CheckStatus.Unknown,
                "Lets the graphics card manage its own memory. Required for DLSS Frame Generation; for other games the effect is small and varies.",
                v == 1 ? "Optional: Settings > System > Display > Graphics > Change default graphics settings, then restart the PC." : null,
                "ms-settings:display-advancedgraphics");
        });

        Try(() =>
        {
            var v = Registry.GetValue(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", null) as int?;
            if (v is null) return new WindowsCheck("Background recording", "Unknown", CheckStatus.Unknown, "Records the last minutes of gameplay in the background.", null, "ms-settings:gaming-gamedvr");
            return new WindowsCheck("Background recording", v == 0 ? "Off" : "On", v == 0 ? CheckStatus.Good : CheckStatus.Advice,
                "Records the last minutes of gameplay all the time, which costs some GPU and disk work.",
                v == 0 ? null : "If you do not use it: Settings > Gaming > Captures > Record what happened > Off.", "ms-settings:gaming-gamedvr");
        });

        Try(() =>
        {
            var guid = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme", null) as string;
            var name = guid is null ? "Unknown" : PowerPlans.GetValueOrDefault(guid, "Custom plan");
            var battery = snapshot.Power.OnAc == Tri.No;
            var status = name == "Power saver" && !battery ? CheckStatus.Advice : name == "Unknown" ? CheckStatus.Unknown : CheckStatus.Good;
            return new WindowsCheck("Power plan", name, status,
                battery ? "You are on battery. ScallyWaagh! keeps frame caps conservative to save charge." : "The power plan decides how fast the CPU may boost.",
                status == CheckStatus.Advice ? "When plugged in, choose Balanced or Best performance in Settings > System > Power." : null, "ms-settings:powersleep");
        });

        Try(() =>
        {
            var d = snapshot.PrimaryDisplay;
            if (d?.Current is null) return new WindowsCheck("Display refresh rate", "Unknown", CheckStatus.Unknown, "Windows did not report the display mode.", null, "ms-settings:display-advanced");
            var best = d.RefreshRatesAtCurrentResolution.DefaultIfEmpty(d.Current.RefreshHz).Max();
            return new WindowsCheck("Display refresh rate", $"{d.Current.RefreshHz} Hz (up to {best} Hz at {d.Current.Resolution})",
                best > d.Current.RefreshHz ? CheckStatus.Advice : CheckStatus.Good,
                "Games can only show as many frames per second as the display refreshes.",
                best > d.Current.RefreshHz ? $"Settings > System > Display > Advanced display > Choose a refresh rate > {best} Hz." : null, "ms-settings:display-advanced");
        });

        Try(() =>
        {
            var d = snapshot.PrimaryDisplay;
            if (d is null || d.HdrSupported != Tri.Yes) return null;
            return new WindowsCheck("HDR", d.HdrEnabled == Tri.Yes ? "On" : "Off (supported)", CheckStatus.Info,
                "Your display supports HDR. HDR games look best with it on; some SDR desktop content can look washed out while it is on.",
                d.HdrEnabled == Tri.Yes ? null : "To try it: Settings > System > Display > Use HDR.", "ms-settings:display-hdr");
        });

        Try(() =>
        {
            var s = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", null) as string ?? "";
            bool autoHdr = s.Contains("AutoHDREnable=1"), windowed = s.Contains("SwapEffectUpgradeEnable=1");
            return new WindowsCheck("Windowed game optimizations", windowed ? "On" : "Off / default",
                windowed ? CheckStatus.Good : CheckStatus.Info,
                $"Lowers latency for borderless and windowed games and allows variable refresh rate there. Auto HDR: {(autoHdr ? "On" : "Off")}.",
                windowed ? null : "Settings > System > Display > Graphics > Optimizations for windowed games.", "ms-settings:display-advancedgraphics");
        });

        Try(() =>
        {
            if (snapshot.Gpus.Count < 2 || !snapshot.Gpus.Any(g => g.IsIntegrated == Tri.Yes)) return null;
            return new WindowsCheck("Graphics card per game", "Two GPUs found", CheckStatus.Advice,
                "This PC has an integrated and a dedicated GPU. Games should run on the dedicated one.",
                "Settings > System > Display > Graphics: add the game and choose High performance.", "ms-settings:display-advancedgraphics");
        });

        list.Add(new WindowsCheck("Security features", "Left alone", CheckStatus.Good,
            "ScallyWaagh! never asks you to turn off Microsoft Defender, Windows Update, Core isolation or other protection for performance.", null, null));
        return list;
    }
}
