namespace ScallyWaagh.Core;

public enum EffectChoice { NoPreference, AlwaysOff, AlwaysOn }

public sealed record EffectInfo(string Id, string Label, string Description, bool AllowsAlwaysOn, bool InCleanImageSet, string? ComfortNote);

/// <summary>Catalogue of effects Personal Preferences can control (PRD Section 21).</summary>
public static class EffectCatalog
{
    public static readonly IReadOnlyList<EffectInfo> All =
    [
        new("motion-blur", "Motion blur", "Smears the image while the camera or objects move.", true, true, "Turning it off also helps with motion sickness."),
        new("bloom", "Bloom", "Glow around bright light sources.", true, false, null),
        new("film-grain", "Film grain", "Noise overlay that imitates film.", true, true, null),
        new("chromatic-aberration", "Chromatic aberration", "Colour fringing towards the screen edges.", true, true, null),
        new("depth-of-field", "Depth of field", "Blurs the background or foreground to imitate a camera lens.", true, false, null),
        new("lens-flare", "Lens flare", "Light streaks and rings from bright sources.", true, false, null),
        new("sun-shafts", "Sun shafts / god rays", "Visible beams of light through fog, trees and windows.", true, false, null),
        new("vignette", "Vignette", "Darkened screen edges.", true, true, null),
        new("lens-dirt", "Lens dirt", "Smudges that appear on bright light.", true, true, null),
        new("camera-shake", "Camera shake", "Shake on hits, explosions and vehicles.", true, false, "Turning it off also helps with motion sickness."),
        new("head-bob", "Head bob", "Camera bounce while walking.", true, false, "Turning it off also helps with motion sickness."),
        new("sharpening", "Sharpening", "Post-process sharpening. Off means 0 or the lowest the game allows.", true, false, null),
        new("screen-flashes", "Screen flashes", "Full-screen flashes, where the game has a setting for them.", false, false, "Turning them off also helps with light sensitivity."),
    ];

    public static EffectInfo? Find(string id) => All.FirstOrDefault(e => e.Id == id);
}

public sealed class PersonalPreferences
{
    public Dictionary<string, EffectChoice> Global { get; set; } = [];
    /// <summary>gameId -> effectId -> choice. A per-game exception beats the global choice.</summary>
    public Dictionary<string, Dictionary<string, EffectChoice>> PerGame { get; set; } = [];

    public EffectChoice GlobalChoice(string effectId) => Global.TryGetValue(effectId, out var c) ? c : EffectChoice.NoPreference;

    public (EffectChoice Choice, bool IsException) Effective(string gameId, string effectId)
    {
        if (PerGame.TryGetValue(gameId, out var map) && map.TryGetValue(effectId, out var c))
            return (c, true);
        return (GlobalChoice(effectId), false);
    }

    public void ApplyCleanImageSet()
    {
        foreach (var e in EffectCatalog.All.Where(e => e.InCleanImageSet))
            Global[e.Id] = EffectChoice.AlwaysOff;
    }
}
