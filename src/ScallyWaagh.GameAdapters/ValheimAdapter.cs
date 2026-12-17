using Microsoft.Win32;
using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

/// <summary>Access to one registry key's DWORD values, so the Valheim adapter can be tested without touching the real registry.</summary>
public interface IRegistryValues
{
    bool KeyExists { get; }
    int? GetDword(string name);
    void SetDword(string name, int value);
    void Delete(string name);
}

public sealed class CurrentUserRegistryValues(string subKey) : IRegistryValues
{
    public bool KeyExists { get { using var k = Registry.CurrentUser.OpenSubKey(subKey); return k is not null; } }

    public int? GetDword(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(subKey);
        var value = k?.GetValue(name);
        if (value is null) return null;
        if (k!.GetValueKind(name) is not RegistryValueKind.DWord) throw new AdapterFormatException($"{name} is not a DWORD");
        return (int)value;
    }

    public void SetDword(string name, int value)
    {
        using var k = Registry.CurrentUser.OpenSubKey(subKey, writable: true) ?? throw new AdapterFormatException("Valheim registry key missing");
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    public void Delete(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>
/// Valheim (Unity). Graphics options are Unity PlayerPrefs in HKCU\Software\IronGate\Valheim, stored as DWORDs whose names
/// carry a fixed hash suffix. Names and value meanings verified on a Steam install (December 2026). Only these exact names are
/// written; a missing name is reported, never created.
/// </summary>
public sealed class ValheimAdapter(IRegistryValues? registry = null) : IGameAdapter
{
    readonly IRegistryValues _reg = registry ?? new CurrentUserRegistryValues(@"Software\IronGate\Valheim");

    public string AdapterId => "valheim";
    public string AdapterVersion => "1.0.0";
    public string GameName => "Valheim";
    public string VerifiedAgainst => "Valheim (Steam), Unity PlayerPrefs in HKCU\\Software\\IronGate\\Valheim";
    public IReadOnlyList<string> ProcessNames => ["valheim"];

    /// <summary>Graphics preset slots that keep their own motion blur / depth of field copy. Kept in step with the main value.</summary>
    static readonly Dictionary<string, string[]> PresetCopies = new()
    {
        ["MotionBlur_h2158824370"] = ["Quality_m_motionBlur_h109877010", "Balanced_m_motionBlur_h2221334077", "Performance_m_motionBlur_h2054281447", "VeryLow_m_motionBlur_h3684488787"],
        ["DOF_h193444936"] = ["Quality_m_depthOfField_h1666524771", "Balanced_m_depthOfField_h3322819340", "Performance_m_depthOfField_h2531519062", "VeryLow_m_depthOfField_h3609668194"],
    };

    const string QualityMode = "GraphicsQualityMode_h1143830910";

    static readonly SettingOption[] OnOff = [new("0", "Off"), new("1", "On")];

    static SettingDefinition Effect(string id, string label, string desc, string effect) =>
        new(id, label, desc, SettingRole.Effect, OnOff, effect, EffectOnValue: "1", EffectOffValue: "0");

    public IReadOnlyList<SettingDefinition> Settings { get; } =
    [
        Effect("MotionBlur_h2158824370", "Motion blur", "Blur while moving the camera.", "motion-blur"),
        Effect("Bloom_h211510662", "Bloom", "Glow around bright lights.", "bloom"),
        Effect("DOF_h193444936", "Depth of field", "Blurs distant or near objects.", "depth-of-field"),
        Effect("ChromaticAberration_h1378604186", "Chromatic aberration", "Colour fringing at screen edges.", "chromatic-aberration"),
        Effect("SunShafts_h4174787446", "Sun shafts", "Visible beams of sunlight.", "sun-shafts"),
        Effect("CameraShake_h3175152520", "Camera shake", "Shake from hits and impacts.", "camera-shake"),
        new("ReduceFlashingLights_h3763746072", "Reduce flashing lights", "Accessibility option that tones down flashes.", SettingRole.Effect,
            [new("0", "Off (flashes shown)"), new("1", "On (flashes reduced)")], "screen-flashes", EffectOnValue: "0", EffectOffValue: "1"),
        new("FPSLimit_h2286199605", "Frame rate limit", "Maximum frames per second.", SettingRole.FpsCap,
            [new("30", "30 FPS"), new("60", "60 FPS"), new("90", "90 FPS"), new("120", "120 FPS"), new("144", "144 FPS"), new("165", "165 FPS"),
             new("240", "240 FPS"), new("360", "360 FPS"), new("361", "No limit")], AllowsUnlistedCurrentValue: true),
        new("VSync_h223806132", "V-Sync", "Syncs frames to the display refresh.", SettingRole.VSync, OnOff),
        new("AntiAliasing_h2021560769", "Anti-aliasing", "Smooths jagged edges.", SettingRole.AntiAliasing, OnOff),
        new("ShadowQuality_h2692908302", "Shadow quality", "Shadow resolution.", SettingRole.Shadows, [new("0", "Low"), new("1", "Medium"), new("2", "High")]),
        new("DistantShadows_h1843906401", "Distant shadows", "Shadows far from the camera.", SettingRole.Shadows, OnOff),
        new("SSAO_h2089437707", "Ambient occlusion", "Soft contact shadows (SSAO).", SettingRole.AmbientOcclusion, OnOff),
        new("PointLightShadows_h1759565890", "Point light shadows", "Shadows cast by torches and fires.", SettingRole.Lighting, OnOff),
        new("SoftPart_h3900822588", "Soft particles", "Smooths where smoke and particles meet surfaces.", SettingRole.EffectsQuality, OnOff),
        new("Tesselation_h3657420608", "Tessellation", "Extra terrain geometry detail.", SettingRole.Detail, OnOff),
    ];

    public IReadOnlyList<string> Notes
    {
        get
        {
            var notes = new List<string> { "Valheim keeps its options in the Windows registry under your user account; ScallyWaagh! backs up and restores the exact values." };
            try
            {
                if (_reg.GetDword(QualityMode) is int m && m != 100)
                    notes.Add("Valheim is on a graphics preset. If the game resets a changed option on launch, pick the Custom preset in Valheim once, then apply again.");
            }
            catch { }
            return notes;
        }
    }

    public bool Matches(GameInstallation game) =>
        game.ExternalId == "892970" || game.Name.Equals("Valheim", StringComparison.OrdinalIgnoreCase);

    public AdapterProbe Probe()
    {
        if (!_reg.KeyExists) return new(false, "", "Valheim has not saved its options yet. Start the game once, then rescan.");
        try { ReadCurrent(); return new(true, @"HKCU\Software\IronGate\Valheim", "Verified settings found."); }
        catch (AdapterFormatException ex) { return new(false, @"HKCU\Software\IronGate\Valheim", $"Unexpected format: {ex.Message}. No changes will be made."); }
    }

    IEnumerable<string> AllNames => Settings.Select(s => s.Id).Concat(PresetCopies.Values.SelectMany(v => v));

    public IReadOnlyDictionary<string, string?> ReadCurrent()
    {
        if (!_reg.KeyExists) throw new AdapterFormatException("Valheim registry key missing");
        return Settings.ToDictionary(s => s.Id, s => _reg.GetDword(s.Id)?.ToString());
    }

    public AdapterBackup CreateBackup(string backupFolder)
    {
        var values = AllNames.ToDictionary(n => n, n => _reg.GetDword(n)?.ToString());
        Directory.CreateDirectory(backupFolder);
        File.WriteAllText(Path.Combine(backupFolder, "valheim-registry.json"), System.Text.Json.JsonSerializer.Serialize(values, Json.Options));
        return new AdapterBackup("registry", @"HKCU\Software\IronGate\Valheim", null, null, values);
    }

    public void Write(IReadOnlyDictionary<string, string> changes)
    {
        foreach (var (id, value) in changes)
        {
            var def = Settings.FirstOrDefault(s => s.Id == id) ?? throw new AdapterFormatException($"Unknown setting {id}");
            if (!int.TryParse(value, out var v)) throw new AdapterFormatException($"{def.Label}: {value} is not a number");
            if (_reg.GetDword(id) is null) throw new AdapterFormatException($"{def.Label} is not present in Valheim's settings");
            _reg.SetDword(id, v);
            if (PresetCopies.TryGetValue(id, out var copies))
                foreach (var c in copies.Where(c => _reg.GetDword(c) is not null))
                    _reg.SetDword(c, v);
        }
    }

    public void Restore(AdapterBackup backup)
    {
        foreach (var (name, value) in backup.Values)
        {
            if (value is null) _reg.Delete(name);
            else _reg.SetDword(name, int.Parse(value));
        }
    }

    public string CurrentFingerprint() =>
        string.Join(";", AllNames.Select(n => $"{n}={_reg.GetDword(n)}"));
}
