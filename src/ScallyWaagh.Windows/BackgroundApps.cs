using System.Diagnostics;
using ScallyWaagh.Core;

namespace ScallyWaagh.Windows;

/// <summary>Lists processes with category, measured CPU/RAM (and GPU when Windows exposes it), and closes approved apps gracefully.</summary>
public sealed class BackgroundAppService
{
    static readonly HashSet<string> Security = new(StringComparer.OrdinalIgnoreCase)
    {
        "MsMpEng", "NisSrv", "MpDefenderCoreService", "SecurityHealthSystray", "SecurityHealthService", "smartscreen", "MsSense",
        "avp", "avgui", "AvastUI", "AvastSvc", "bdagent", "vsserv", "ekrn", "egui", "mbam", "MBAMService", "NortonSecurity", "ccSvcHst", "mcshield",
    };

    static readonly HashSet<string> GameStack = new(StringComparer.OrdinalIgnoreCase)
    {
        // launchers
        "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "Battle.net", "Agent", "BlizzardBrowser", "GalaxyClient",
        "GalaxyClient Helper", "GOG Galaxy Notifications Renderer", "upc", "UplayWebCore", "UbisoftConnect", "EADesktop", "EABackgroundService", "EALocalHostSvc",
        "RiotClientServices", "RiotClientUx", "RiotClientCrashHandler", "Rockstar Games Launcher", "LauncherPatcher", "SocialClubHelper", "XboxPcApp", "GamingServices",
        "GamingServicesNet", "Loading Bay", "Amazon Games UI", "CurseForge", "Overwolf",
        // anti-cheat
        "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64", "vgc", "vgtray", "FACEIT", "faceitservice", "EAAntiCheat.GameServiceLauncher", "mhyprot",
        // graphics, audio and input drivers
        "nvcontainer", "NVDisplay.Container", "nvsphelper64", "NVIDIA Overlay", "NVIDIA Share", "NVIDIA Web Helper", "nvidia app", "RadeonSoftware", "AMDRSServ",
        "atieclxx", "atiesrxx", "amdow", "IntelGraphicsSoftware", "igfxEM", "RtkAudUService64", "RtkAudioUniversalService", "audiodg", "NahimicSvc64",
        "lghub", "lghub_agent", "lghub_updater", "RazerCentralService", "Razer Synapse Service", "iCUE", "Corsair.Service", "SteelSeriesGG", "ArmouryCrate",
        // network / VPN infrastructure
        "openvpn", "openvpnserv", "wireguard", "tailscale", "tailscaled", "nordvpn", "NordVPN", "expressvpn", "ProtonVPN", "mullvad-daemon", "Cloudflare WARP",
    };

    /// <summary>Apps that may hold unsaved work, calls, recordings or streams. They are shown with a warning and never auto-closed unless you approve them.</summary>
    static readonly Dictionary<string, string> Sensitive = new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = "Voice chat may be active.", ["ms-teams"] = "A call may be active.", ["Teams"] = "A call may be active.", ["Zoom"] = "A call may be active.",
        ["slack"] = "A call may be active.", ["obs64"] = "Recording or streaming may be active.", ["obs32"] = "Recording or streaming may be active.",
        ["chrome"] = "Browser: open tabs and downloads.", ["msedge"] = "Browser: open tabs and downloads.", ["firefox"] = "Browser: open tabs and downloads.",
        ["opera"] = "Browser: open tabs and downloads.", ["brave"] = "Browser: open tabs and downloads.", ["OneDrive"] = "Cloud sync in progress.",
        ["Dropbox"] = "Cloud sync in progress.", ["WINWORD"] = "May have unsaved documents.", ["EXCEL"] = "May have unsaved documents.",
        ["POWERPNT"] = "May have unsaved documents.", ["notepad"] = "May have unsaved text.", ["Code"] = "May have unsaved files.",
        ["Narrator"] = "Accessibility software.", ["Magnify"] = "Accessibility software.", ["uTorrent"] = "Downloads may be active.", ["qbittorrent"] = "Downloads may be active.",
    };

    readonly string _self = Environment.ProcessPath ?? "";

    public IReadOnlyList<ProcessView> Scan(IReadOnlyList<GameInstallation> games, int sampleMs = 700)
    {
        var at = DateTimeOffset.Now;
        var first = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses()) using (p) { try { first[p.Id] = p.TotalProcessorTime; } catch { } }
        var sw = Stopwatch.StartNew();
        Thread.Sleep(sampleMs);
        var gpu = GpuUsage.PerProcess();
        var elapsed = sw.Elapsed.TotalMilliseconds;
        var cores = Environment.ProcessorCount;
        var installs = games.Select(g => GameInstallation.NormalizePath(g.InstallPath) + "\\").ToList();
        var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

        var list = new List<ProcessView>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id is 0 or 4) continue;
                    var path = ProcessMonitor.ImagePath(p.Id);
                    double? cpu = null;
                    try { if (first.TryGetValue(p.Id, out var t0)) cpu = Math.Round((p.TotalProcessorTime - t0).TotalMilliseconds / (elapsed * cores) * 100, 1); } catch { }
                    long? ram = null;
                    try { ram = p.WorkingSet64; } catch { }
                    bool window = false;
                    try { window = p.MainWindowHandle != IntPtr.Zero; } catch { }
                    string? publisher = null;
                    if (path is not null) { try { publisher = FileVersionInfo.GetVersionInfo(path).CompanyName; } catch { } }
                    var (cat, reason, allow) = Classify(p, path, windir, installs);
                    var warnings = new List<string>();
                    if (Sensitive.TryGetValue(p.ProcessName, out var w)) warnings.Add(w);
                    list.Add(new ProcessView(p.Id, p.ProcessName, path, publisher, cat, reason, cpu, ram,
                        gpu.TryGetValue(p.Id, out var g) ? Math.Round(g, 1) : null, window, allow?.Id, warnings, at));
                }
                catch { /* process exited during the scan */ }
            }
        }
        return list;
    }

    (ProcessCategory, string, AllowlistEntry?) Classify(Process p, string? path, string windir, List<string> installs)
    {
        int session = -1;
        try { session = p.SessionId; } catch { }
        if (path is not null && string.Equals(path, _self, StringComparison.OrdinalIgnoreCase)) return (ProcessCategory.Protected, "ScallyWaagh! itself.", null);
        if (Security.Contains(p.ProcessName) || (path?.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase) ?? false))
            return (ProcessCategory.Protected, "Security software is never touched.", null);
        if (session == 0) return (ProcessCategory.Protected, "Windows service: never touched.", null);
        if (p.ProcessName is "Narrator" or "Magnify" or "osk" or "VoiceAccess" or "LiveCaptions")
            return (ProcessCategory.Protected, "Accessibility software: never touched.", null);
        if (path is null) return (ProcessCategory.Protected, "Protected process (Windows does not allow reading it).", null);
        var norm = GameInstallation.NormalizePath(path);
        if (installs.Any(i => norm.StartsWith(i, StringComparison.Ordinal))) return (ProcessCategory.GameDependency, "Part of an installed game.", null);
        if (GameStack.Contains(p.ProcessName)) return (ProcessCategory.GameDependency, "Launcher, anti-cheat, driver or network software: never closed.", null);
        if (path.StartsWith(windir, StringComparison.OrdinalIgnoreCase)) return (ProcessCategory.Protected, "Part of Windows: never touched.", null);
        if (BloatwareAllowlist.Match(path) is { } entry) return (ProcessCategory.OptionalBackground, $"{entry.Name}: {entry.Description}", entry);
        bool window = false;
        try { window = p.MainWindowHandle != IntPtr.Zero; } catch { }
        if (window) return (ProcessCategory.UserApplication, "An app you opened. Closed only if you ask or approve it.", null);
        return (ProcessCategory.Unknown, "Background process with unknown dependencies: left alone.", null);
    }

    /// <summary>Asks the app to close the way its own X button would. Never force-kills. Apps that ask to save work stay open and are reported as skipped.</summary>
    public CleanupAction CloseGracefully(ProcessView v, string? gameName, int waitMs = 8000)
    {
        try
        {
            using var p = Process.GetProcessById(v.Pid);
            if (ProcessMonitor.ImagePath(p.Id) is not { } path || !string.Equals(path, v.Path, StringComparison.OrdinalIgnoreCase))
                return new(DateTimeOffset.Now, gameName, v.Name, "skipped", "The process changed since the scan; nothing was done.");
            if (p.MainWindowHandle == IntPtr.Zero)
                return new(DateTimeOffset.Now, gameName, v.Name, "skipped", "No window to close gracefully.");
            if (!p.CloseMainWindow())
                return new(DateTimeOffset.Now, gameName, v.Name, "failed", "The app did not accept the close request.", v.RamBytes);
            if (p.WaitForExit(waitMs))
                return new(DateTimeOffset.Now, gameName, v.Name, "closed", "Closed gracefully.", v.RamBytes);
            return new(DateTimeOffset.Now, gameName, v.Name, "skipped", "Still open after the close request (it may be asking to save work). Left running.", v.RamBytes);
        }
        catch (ArgumentException)
        {
            return new(DateTimeOffset.Now, gameName, v.Name, "skipped", "Already closed.");
        }
        catch (Exception ex)
        {
            return new(DateTimeOffset.Now, gameName, v.Name, "failed", $"Could not close: {ex.Message}");
        }
    }

    public static CleanupAction Relaunch(CleanupAction closed, string exePath)
    {
        try
        {
            if (exePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
                return closed with { At = DateTimeOffset.Now, Result = "not relaunched", Reason = "Store apps cannot be reopened automatically; open it from Start." };
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            return closed with { At = DateTimeOffset.Now, Result = "relaunched", Reason = "Reopened after the game. Unsaved state from before is not restored." };
        }
        catch (Exception ex) { return closed with { At = DateTimeOffset.Now, Result = "not relaunched", Reason = ex.Message }; }
    }
}

/// <summary>GPU utilisation per process from the "GPU Engine" performance counters (no admin needed). Empty when unavailable.</summary>
public static class GpuUsage
{
    static readonly PerformanceCounterCategory? Category = Create();

    static PerformanceCounterCategory? Create()
    {
        try { return PerformanceCounterCategory.Exists("GPU Engine") ? new PerformanceCounterCategory("GPU Engine") : null; }
        catch { return null; }
    }

    /// <summary>Reads every GPU engine instance in one call, twice, and computes the 3D-engine utilisation per process id.</summary>
    public static Dictionary<int, double> PerProcess(int sampleMs = 0)
    {
        var result = new Dictionary<int, double>();
        if (Category is null) return result;
        try
        {
            var a = Category.ReadCategory()["Utilization Percentage"];
            Thread.Sleep(sampleMs > 0 ? sampleMs : 400);
            var b = Category.ReadCategory()["Utilization Percentage"];
            if (a is null || b is null) return result;
            foreach (InstanceData nb in b.Values)
            {
                var name = nb.InstanceName;
                if (!name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                var na = a[name];
                if (na is null) continue;
                var v = CounterSample.Calculate(na.Sample, nb.Sample);
                var parts = name.Split('_');
                var idx = Array.IndexOf(parts, "pid");
                if (idx >= 0 && idx + 1 < parts.Length && int.TryParse(parts[idx + 1], out var pid))
                    result[pid] = result.GetValueOrDefault(pid) + v;
            }
        }
        catch { /* counters not available on this PC: callers show Unknown */ }
        return result;
    }
}