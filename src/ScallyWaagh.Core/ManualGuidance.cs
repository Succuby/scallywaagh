namespace ScallyWaagh.Core;

/// <summary>Checklist for games without a verified adapter (PRD 4.4, 21). Nothing here is applied automatically.</summary>
public static class ManualGuidance
{
    public static IReadOnlyList<string> For(GameInstallation game, GameProfile profile, PersonalPreferences prefs, DisplayInfo? display, IReadOnlyList<string>? usableUpscalers = null)
    {
        var list = new List<string>();
        if (display?.Current is DisplayMode d)
        {
            list.Add($"Set the game's resolution to {d.Width}x{d.Height} (your Windows desktop mode on {display.Title}). Keep this at every budget.");
            int cap = profile.TargetFps ?? (profile.OverallBudget switch
            {
                >= 75 => d.RefreshHz,
                >= 50 => d.RefreshHz >= 120 ? Math.Max(60, d.RefreshHz / 2) : d.RefreshHz,
                _ => Math.Min(60, d.RefreshHz)
            });
            list.Add($"Set a frame rate limit of about {Math.Min(cap, d.RefreshHz)} FPS (your display runs at {d.RefreshHz} Hz).");
        }
        if (profile.GpuBudget <= 50)
        {
            list.Add("Lower shadows, global illumination / ray tracing and volumetric effects first: they cost the most and change the image least.");
            if (usableUpscalers is { Count: > 0 })
                list.Add($"This game ships {string.Join(", ", usableUpscalers.Where(u => !u.Contains("Frame")))} that your GPU can use: pick its Quality mode rather than lowering the resolution. The output stays sharp; internal rendering is lower (not native).");
            else
                list.Add("If the game offers DLSS, FSR or XeSS, use its Quality mode rather than lowering the resolution. The output stays sharp; internal rendering is lower (not native).");
        }
        list.Add("Keep texture quality high if your graphics card has 8 GB of VRAM or more.");
        if (usableUpscalers?.Any(u => u.Contains("Frame")) == true)
            list.Add("Frame generation is available. It raises displayed FPS but adds input delay and needs a decent base frame rate (about 60 FPS); use it for slower-paced games.");
        foreach (var e in EffectCatalog.All)
        {
            var (choice, _) = prefs.Effective(game.Id, e.Id);
            if (choice == EffectChoice.AlwaysOff) list.Add($"Turn off {e.Label} in the game's graphics options (from your Personal Preferences).");
            if (choice == EffectChoice.AlwaysOn) list.Add($"Turn on {e.Label} in the game's graphics options (from your Personal Preferences).");
        }
        return list;
    }
}
