namespace ScallyWaagh.Core;

public enum CheckStatus { Good, Advice, Info, Unknown }

/// <summary>A read-only Windows setting with guided, user-controlled steps (PRD FR-06). ScallyWaagh! never changes these itself.</summary>
public sealed record WindowsCheck(string Name, string Value, CheckStatus Status, string Explanation, string? HowTo, string? SettingsUri);

public interface IWindowsGamingProbe
{
    IReadOnlyList<WindowsCheck> Check(SystemSnapshot snapshot);
}

public sealed record UpscalerSupport(bool Dlss, bool DlssFrameGen, bool Fsr, bool Xess, bool FsrFrameGen)
{
    public static readonly UpscalerSupport None = new(false, false, false, false, false);
    public bool Any => Dlss || Fsr || Xess;

    public IReadOnlyList<string> Names()
    {
        var l = new List<string>();
        if (Dlss) l.Add("DLSS");
        if (DlssFrameGen) l.Add("DLSS Frame Generation");
        if (Fsr) l.Add("FSR");
        if (FsrFrameGen) l.Add("FSR Frame Generation");
        if (Xess) l.Add("XeSS");
        return l;
    }
}

/// <summary>Finds upscaler libraries shipped with a game (read-only file check) and matches them to the GPU.</summary>
public static class UpscalerDetector
{
    public static UpscalerSupport Detect(string installPath, int maxFiles = 40000)
    {
        if (!Directory.Exists(installPath)) return UpscalerSupport.None;
        bool dlss = false, dlssg = false, fsr = false, fsrfg = false, xess = false;
        int seen = 0;
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10 };
            foreach (var f in Directory.EnumerateFiles(installPath, "*.dll", opts))
            {
                if (++seen > maxFiles) break;
                var n = Path.GetFileName(f).ToLowerInvariant();
                if (n.StartsWith("nvngx_dlssg")) dlssg = true;
                else if (n.StartsWith("nvngx_dlss")) dlss = true;
                else if (n.StartsWith("libxess")) xess = true;
                else if (n.Contains("fidelityfx") || n.StartsWith("ffx_fsr") || n.StartsWith("amd_fsr") || n.Contains("ffx_backend") || n.Contains("-ffxfsr") || n.Contains("-ffxframeinterpolation"))
                {
                    if (n.Contains("framegeneration") || n.Contains("frameinterpolation")) fsrfg = true;
                    else fsr = true;
                }
            }
        }
        catch { /* unreadable folders: report what was seen */ }
        return new UpscalerSupport(dlss, dlssg, fsr, xess, fsrfg);
    }

    /// <summary>What this GPU can actually use. DLSS needs an NVIDIA RTX card; DLSS Frame Generation needs RTX 40 series or newer.</summary>
    public static IReadOnlyList<string> Usable(UpscalerSupport game, GpuInfo? gpu)
    {
        var name = gpu?.Name ?? "";
        bool rtx = name.Contains("RTX", StringComparison.OrdinalIgnoreCase);
        bool rtx40 = rtx && System.Text.RegularExpressions.Regex.IsMatch(name, @"RTX\s*(40|50|60)\d\d");
        var l = new List<string>();
        if (game.Dlss && rtx) l.Add("DLSS");
        if (game.DlssFrameGen && rtx40) l.Add("DLSS Frame Generation");
        if (game.Fsr) l.Add("FSR");
        if (game.FsrFrameGen) l.Add("FSR Frame Generation");
        if (game.Xess) l.Add("XeSS");
        return l;
    }
}
