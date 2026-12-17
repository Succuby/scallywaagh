using System.Globalization;

namespace ScallyWaagh.Core;

public enum RecommendationSource { Unchanged, Automatic, Preference, Custom }

public sealed record SettingRecommendation(
    SettingDefinition Setting,
    string? Current,
    string? Proposed,
    string Reason,
    RecommendationSource Source)
{
    public bool IsChange => Proposed is not null && Proposed != Current;
    public string CurrentLabel => Setting.LabelFor(Current);
    public string ProposedLabel => Setting.LabelFor(Proposed);
}

public sealed record RecommendationInput(
    GameInstallation Game,
    IReadOnlyList<SettingDefinition> Settings,
    IReadOnlyDictionary<string, string?> Current,
    GameProfile Profile,
    PersonalPreferences Preferences,
    SystemSnapshot System,
    DisplayInfo? Display);

public sealed record Recommendation(
    IReadOnlyList<SettingRecommendation> Items,
    IReadOnlyList<string> Warnings,
    string Confidence,
    string DisplayContext)
{
    public IReadOnlyDictionary<string, string> Changes =>
        Items.Where(i => i.IsChange).ToDictionary(i => i.Setting.Id, i => i.Proposed!);
}

public interface IRecommendationEngine
{
    Recommendation Recommend(RecommendationInput input);
}

/// <summary>
/// First-iteration rules (PRD Section 7, 17, 18, 21). Visual fidelity first: output stays at the Windows desktop mode,
/// textures and anti-aliasing are protected, expensive effects go down first. Nothing here predicts FPS.
/// </summary>
public sealed class RuleBasedRecommendationEngine : IRecommendationEngine
{
    public Recommendation Recommend(RecommendationInput input)
    {
        var p = input.Profile;
        var warnings = new List<string>();
        var desktop = input.Display?.Current;
        var gpuFraction = Fraction(p.GpuBudget, p.Preference);
        var cpuFraction = Fraction(p.CpuBudget, p.Preference);
        var vram = input.System.PrimaryGpu?.DedicatedVramBytes;
        var items = new List<SettingRecommendation>();
        var battery = input.System.Power.OnAc == Tri.No;
        if (battery) warnings.Add("Running on battery: frame caps are held at 60 FPS or lower to save charge. Plug in for the full recommendation.");

        foreach (var s in input.Settings)
        {
            input.Current.TryGetValue(s.Id, out var current);
            var rec = s.Role switch
            {
                SettingRole.Effect => ForEffect(input, s, current),
                SettingRole.OutputResolution => ForResolution(s, current, desktop),
                SettingRole.RenderScale => ForRenderScale(s, current, p),
                SettingRole.FpsCap => ForFpsCap(s, current, p, desktop, battery),
                SettingRole.VSync => Keep(s, current, "Left as is: variable refresh rate (G-Sync/FreeSync) support could not be confirmed, so ScallyWaagh! does not change V-Sync automatically."),
                SettingRole.Textures => ForTextures(s, current, vram),
                SettingRole.AntiAliasing => ForLevel(s, current, Math.Max(gpuFraction, 0.67), "Anti-aliasing is kept high to keep edges and text clean."),
                SettingRole.ViewDistance or SettingRole.Foliage or SettingRole.Detail =>
                    ForLevel(s, current, Math.Min(gpuFraction, cpuFraction), "Uses both CPU and GPU, so it follows the lower of your CPU and GPU targets."),
                SettingRole.Shading => ForLevel(s, current, Math.Min(1, gpuFraction + 0.15), "Shading affects how every surface looks, so it is reduced last."),
                _ => ForLevel(s, current, gpuFraction, RoleReason(s.Role)),
            };

            // Custom-tab overrides always win over automatic choices; Personal Preferences only lose to a per-game exception,
            // which is itself stored as a preference, so a custom edit on an effect is honoured too.
            if (p.CustomOverrides.TryGetValue(s.Id, out var custom) && s.IsValid(custom))
                rec = rec with { Proposed = custom, Reason = "Your custom choice for this game.", Source = RecommendationSource.Custom };

            items.Add(rec);
        }

        if (desktop is not null && desktop.Width >= 3840 && p.GpuBudget <= 25)
            warnings.Add("A 25% GPU target at a 4K desktop may not stay playable at good image quality. ScallyWaagh! keeps the 4K output and lowers effects and frame cap first; usage may go above the target.");
        if (input.System.Memory.TotalBytes is long total && total * p.RamBudget / 100 < 8L * 1024 * 1024 * 1024)
            warnings.Add($"{p.RamBudget}% of your RAM is under 8 GB. Many modern games need more; RAM budgets are alerts only and nothing is trimmed or closed.");
        if (vram is null)
            warnings.Add("GPU memory (VRAM) could not be read, so texture advice is conservative.");
        if (desktop is not null && input.Display!.RefreshRatesAtCurrentResolution.DefaultIfEmpty(0).Max() is int best && best > desktop.RefreshHz)
            warnings.Add($"Your desktop runs at {desktop.RefreshHz} Hz, but this display also offers {best} Hz at {desktop.Resolution}. Frame caps follow the current {desktop.RefreshHz} Hz. To use {best} Hz, change it in Windows Settings > System > Display > Advanced display; ScallyWaagh! never changes it for you.");
        if (desktop is null)
            warnings.Add("The display's desktop mode could not be read, so resolution and frame cap are left as they are.");

        var displayContext = desktop is null
            ? "Desktop display mode: Unknown"
            : $"Desktop display mode: {desktop} on {input.Display!.Title}";

        return new Recommendation(items, warnings, "Heuristic: estimated, not benchmarked. Actual FPS is not predicted.", displayContext);
    }

    /// <summary>Render scale as a percentage. Games store it either as a percent (Satisfactory: 77) or a fraction (WoW: 0.77).</summary>
    public static double? RenderScalePercent(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (d <= 2.0 ? d * 100 : d) : null;

    public static double Fraction(int budget, QualityPreference pref)
    {
        double f = budget switch { >= 100 => 1.0, >= 75 => 0.85, >= 50 => 0.6, _ => 0.35 };
        f += pref switch { QualityPreference.Performance => -0.15, QualityPreference.Quality => 0.15, _ => 0 };
        return Math.Clamp(f, 0, 1);
    }

    static string RoleReason(SettingRole role) => role switch
    {
        SettingRole.Shadows => "Shadows are one of the most expensive effects; they go down first at lower GPU targets.",
        SettingRole.GlobalIllumination => "Global illumination is GPU-heavy; reduced at lower GPU targets.",
        SettingRole.Reflections => "Reflections are GPU-heavy with moderate visual impact.",
        SettingRole.AmbientOcclusion => "Ambient occlusion costs GPU time for soft contact shadows.",
        SettingRole.PostProcess => "Post-processing quality follows your GPU target.",
        SettingRole.EffectsQuality => "Particle and effect quality follows your GPU target.",
        SettingRole.Lighting => "Lighting detail follows your GPU target.",
        _ => "Follows your GPU target."
    };

    static SettingRecommendation Keep(SettingDefinition s, string? current, string reason) =>
        new(s, current, current, reason, RecommendationSource.Unchanged);

    static SettingRecommendation ForLevel(SettingDefinition s, string? current, double fraction, string reason)
    {
        if (current is null) return Keep(s, current, "Not present in the game's config; left alone.");
        var n = s.Options.Count;
        if (n == 0) return Keep(s, current, reason);
        var idx = (int)Math.Round(fraction * (n - 1), MidpointRounding.AwayFromZero);
        var proposed = s.Options[Math.Clamp(idx, 0, n - 1)].Value;
        return new(s, current, proposed, reason, proposed == current ? RecommendationSource.Unchanged : RecommendationSource.Automatic);
    }

    static SettingRecommendation ForTextures(SettingDefinition s, string? current, long? vram)
    {
        const long GB = 1024L * 1024 * 1024;
        double f = vram switch { null => 0.67, < 4 * GB => 0.34, < 6 * GB => 0.67, _ => 1.0 };
        var reason = vram is null
            ? "VRAM unknown, so textures are kept at a safe high level."
            : $"Textures barely cost FPS while they fit in VRAM ({Format.Bytes(vram)}); kept as sharp as memory allows.";
        return ForLevel(s, current, f, reason);
    }

    static SettingRecommendation ForEffect(RecommendationInput input, SettingDefinition s, string? current)
    {
        if (s.EffectId is null || current is null) return Keep(s, current, "Not present in the game's config; left alone.");
        var (choice, isException) = input.Preferences.Effective(input.Game.Id, s.EffectId);
        var label = EffectCatalog.Find(s.EffectId)?.Label ?? s.Label;
        var origin = isException ? "your exception for this game" : "Personal Preferences";
        return choice switch
        {
            EffectChoice.AlwaysOff when s.EffectOffValue is not null =>
                new(s, current, s.EffectOffValue, $"{label} off: from {origin}.", RecommendationSource.Preference),
            EffectChoice.AlwaysOn when s.EffectOnValue is not null =>
                new(s, current, s.EffectOnValue, $"{label} on: from {origin}.", RecommendationSource.Preference),
            _ => Keep(s, current, "No preference set; left as it is.")
        };
    }

    static SettingRecommendation ForResolution(SettingDefinition s, string? current, DisplayMode? desktop)
    {
        if (desktop is null || current is null) return Keep(s, current, "Desktop mode unknown; output resolution left alone.");
        var want = $"{desktop.Width}x{desktop.Height}";
        if (s.IsValid(want))
            return new(s, current, want, $"Matches your Windows desktop mode ({want}) at every budget. Budgets never lower output resolution.",
                want == current ? RecommendationSource.Unchanged : RecommendationSource.Automatic);
        return Keep(s, current, $"This game's verified options do not include your desktop mode {want}; left as is.");
    }

    static SettingRecommendation ForRenderScale(SettingDefinition s, string? current, GameProfile p)
    {
        if (current is null) return Keep(s, current, "Not present in the game's config; left alone.");
        double target = p.GpuBudget switch { >= 75 => 100, >= 50 => 77, _ => 67 };
        if (p.Preference == QualityPreference.Quality) target = Math.Min(100, target + 10);
        if (p.Preference == QualityPreference.Performance && p.GpuBudget < 100) target -= 10;
        var best = s.Options
            .Select(o => (o, v: RenderScalePercent(o.Value) ?? double.NaN))
            .Where(x => !double.IsNaN(x.v))
            .OrderBy(x => Math.Abs(x.v - target)).Select(x => x.o.Value).FirstOrDefault() ?? current;
        var reason = RenderScalePercent(best) >= 99.9
            ? "Renders at full output resolution (native)."
            : $"Internal render at {s.LabelFor(best)} of the output, reconstructed by the game's upscaler. Output resolution is unchanged; this is not native rendering.";
        return new(s, current, best, reason, best == current ? RecommendationSource.Unchanged : RecommendationSource.Automatic);
    }

    static SettingRecommendation ForFpsCap(SettingDefinition s, string? current, GameProfile p, DisplayMode? desktop, bool battery = false)
    {
        if (current is null) return Keep(s, current, "Not present in the game's config; left alone.");
        if (desktop is null) return Keep(s, current, "Refresh rate unknown; frame cap left alone.");
        int refresh = desktop.RefreshHz;
        int desired = p.TargetFps ?? (p.OverallBudget switch
        {
            >= 75 => refresh,
            >= 50 => refresh >= 120 ? Math.Max(60, refresh / 2) : refresh,
            _ => Math.Min(60, refresh)
        });
        desired = Math.Min(desired, refresh);
        if (battery) desired = Math.Min(desired, 60);
        var numeric = s.Options
            .Select(o => (o, v: double.TryParse(o.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0))
            .Where(x => x.v > 0).ToList();
        if (numeric.Count == 0) return Keep(s, current, "No numeric frame caps available.");
        var pick = numeric.Where(x => x.v <= desired).OrderByDescending(x => x.v).Select(x => x.o.Value).FirstOrDefault()
                   ?? numeric.OrderBy(x => x.v).First().o.Value;
        var reason = battery
            ? $"On battery: capped at {Math.Min(60, refresh)} FPS or lower to save charge (display {refresh} Hz)."
            : $"Your display runs at {refresh} Hz. A cap at or below that saves GPU work and power and keeps frame times even.";
        return new(s, current, pick, reason, pick == current ? RecommendationSource.Unchanged : RecommendationSource.Automatic);
    }
}
