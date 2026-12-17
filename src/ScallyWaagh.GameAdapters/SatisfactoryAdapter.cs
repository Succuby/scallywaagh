using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

/// <summary>
/// Satisfactory (Unreal Engine 5). Verified against GameUserSettings.ini written by the 1.x Steam release
/// (FGGameUserSettings Version = 5). Quality groups live both in [ScalabilityGroups] and in the game's own mIntValues list;
/// both are updated together so the game does not revert one from the other.
/// </summary>
public sealed class SatisfactoryAdapter : IGameAdapter
{
    const string FG = "/Script/FactoryGame.FGGameUserSettings";
    const string SG = "ScalabilityGroups";
    readonly string? _pathOverride;

    public SatisfactoryAdapter(string? configPathOverride = null) => _pathOverride = configPathOverride;

    public string AdapterId => "satisfactory";
    public string AdapterVersion => "1.0.0";
    public string GameName => "Satisfactory";
    public string VerifiedAgainst => "Satisfactory 1.x (Steam), GameUserSettings.ini Version 5";
    public IReadOnlyList<string> ProcessNames => ["FactoryGameSteam-Win64-Shipping", "FactoryGameEGS-Win64-Shipping", "FactoryGame-Win64-Shipping", "FactoryGameSteam", "FactoryGameEGS", "FactoryGame"];

    public IReadOnlyList<string> Notes =>
    [
        "Motion blur and the other effects in Personal Preferences are not stored in this file, so set them in the game's Options > Video.",
        "The upscaler choice (FG.UpScalingMethod) is read-only here; its values are not verified yet.",
    ];

    static readonly SettingOption[] Levels = [new("0", "Low"), new("1", "Medium"), new("2", "High"), new("3", "Ultra")];

    static SettingDefinition Q(string key, string label, string desc, SettingRole role) => new($"sg.{key}", label, desc, role, Levels);

    public IReadOnlyList<SettingDefinition> Settings { get; } =
    [
        new("resolution", "Output resolution", "Resolution the game outputs. Kept at your Windows desktop mode by default.", SettingRole.OutputResolution,
            new[] { "1280x720", "1600x900", "1920x1080", "2560x1080", "2560x1440", "3440x1440", "3840x1600", "3840x2160", "5120x1440", "5120x2160" }
                .Select(r => new SettingOption(r, r)).ToList(), AllowsUnlistedCurrentValue: true),
        new("r.screenpercentage", "Render scale", "Internal render resolution as a % of the output, before the game's upscaler.", SettingRole.RenderScale,
            new[] { 50, 60, 67, 77, 85, 100 }.Select(v => new SettingOption(IniDocument.F6(v), $"{v}%")).ToList(), AllowsUnlistedCurrentValue: true),
        new("FrameRateLimit", "Frame rate limit", "Maximum frames per second. A cap saves power and evens out frame times.", SettingRole.FpsCap,
            [new(IniDocument.F6(30), "30 FPS"), new(IniDocument.F6(60), "60 FPS"), new(IniDocument.F6(90), "90 FPS"), new(IniDocument.F6(120), "120 FPS"),
             new(IniDocument.F6(144), "144 FPS"), new(IniDocument.F6(165), "165 FPS"), new(IniDocument.F6(240), "240 FPS"), new(IniDocument.F6(0), "Unlimited")],
            AllowsUnlistedCurrentValue: true),
        new("bUseVSync", "V-Sync", "Syncs frames to the display refresh. Removes tearing, adds a little input delay.", SettingRole.VSync,
            [new("False", "Off"), new("True", "On")]),
        Q("TextureQuality", "Textures", "Texture sharpness. Costs VRAM, little FPS.", SettingRole.Textures),
        Q("AntiAliasingQuality", "Anti-aliasing", "Smooths jagged edges.", SettingRole.AntiAliasing),
        Q("ShadingQuality", "Shading", "Surface material detail.", SettingRole.Shading),
        Q("ShadowQuality", "Shadows", "Shadow resolution and distance. Expensive.", SettingRole.Shadows),
        Q("GlobalIlluminationQuality", "Global illumination", "Bounced light (Lumen). Very expensive.", SettingRole.GlobalIllumination),
        Q("ReflectionQuality", "Reflections", "Reflection quality.", SettingRole.Reflections),
        Q("PostProcessQuality", "Post-processing", "Post effects quality.", SettingRole.PostProcess),
        Q("EffectsQuality", "Effects", "Particles and visual effects.", SettingRole.EffectsQuality),
        Q("CloudQuality", "Clouds", "Volumetric cloud quality.", SettingRole.EffectsQuality),
        Q("ViewDistanceQuality", "View distance", "How far detail is drawn. Uses CPU and GPU.", SettingRole.ViewDistance),
        Q("FoliageQuality", "Foliage", "Grass and plant density.", SettingRole.Foliage),
    ];

    public bool Matches(GameInstallation game) =>
        game.ExternalId == "526870" || game.Name.Equals("Satisfactory", StringComparison.OrdinalIgnoreCase);

    string? ConfigPath()
    {
        if (_pathOverride is not null) return _pathOverride;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FactoryGame", "Saved", "Config");
        foreach (var sub in new[] { "Windows", "WindowsNoEditor" })
        {
            var p = Path.Combine(root, sub, "GameUserSettings.ini");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public AdapterProbe Probe()
    {
        var p = ConfigPath();
        if (p is null) return new(false, "", "No GameUserSettings.ini yet. Start the game once so it creates its settings, then rescan.");
        try { Load(p); return new(true, p, "Verified settings file found."); }
        catch (AdapterFormatException ex) { return new(false, p, $"Settings file has an unexpected format: {ex.Message}. No changes will be made."); }
    }

    static IniDocument Load(string path)
    {
        var doc = IniDocument.Parse(File.ReadAllBytes(path));
        if (!doc.HasSection(FG)) throw new AdapterFormatException("FGGameUserSettings section missing");
        var version = doc.Get(FG, "Version");
        if (version is not null && version != "5") throw new AdapterFormatException($"settings Version {version} (verified: 5)");
        return doc;
    }

    string RequirePath() => ConfigPath() ?? throw new AdapterFormatException("Settings file not found");

    public IReadOnlyDictionary<string, string?> ReadCurrent()
    {
        var doc = Load(RequirePath());
        var r = new Dictionary<string, string?>();
        foreach (var s in Settings)
        {
            r[s.Id] = s.Id switch
            {
                "resolution" => doc.Get(FG, "ResolutionSizeX") is string x && doc.Get(FG, "ResolutionSizeY") is string y ? $"{x}x{y}" : null,
                "r.screenpercentage" => IniDocument.NormalizeFloat(doc.GetTuple(FG, "mFloatValues", "r.screenpercentage")),
                "FrameRateLimit" => IniDocument.NormalizeFloat(doc.Get(FG, "FrameRateLimit")),
                "bUseVSync" => doc.Get(FG, "bUseVSync"),
                _ => doc.GetTuple(FG, "mIntValues", s.Id) ?? doc.Get(SG, s.Id),
            };
        }
        return r;
    }

    public AdapterBackup CreateBackup(string backupFolder) => FileBackup.Create(RequirePath(), backupFolder);

    public void Write(IReadOnlyDictionary<string, string> changes)
    {
        var path = RequirePath();
        var doc = Load(path);
        foreach (var (id, value) in changes)
        {
            var def = Settings.FirstOrDefault(s => s.Id == id) ?? throw new AdapterFormatException($"Unknown setting {id}");
            switch (id)
            {
                case "resolution":
                    var parts = value.Split('x');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out _) || !int.TryParse(parts[1], out _)) throw new AdapterFormatException($"Bad resolution {value}");
                    doc.Set(FG, "ResolutionSizeX", parts[0]);
                    doc.Set(FG, "ResolutionSizeY", parts[1]);
                    if (doc.Get(FG, "LastUserConfirmedResolutionSizeX") is not null) doc.Set(FG, "LastUserConfirmedResolutionSizeX", parts[0]);
                    if (doc.Get(FG, "LastUserConfirmedResolutionSizeY") is not null) doc.Set(FG, "LastUserConfirmedResolutionSizeY", parts[1]);
                    break;
                case "r.screenpercentage":
                    doc.SetTuple(FG, "mFloatValues", "r.screenpercentage", value);
                    break;
                case "FrameRateLimit":
                case "bUseVSync":
                    doc.Set(FG, id, value);
                    break;
                default:
                    bool any = false;
                    if (doc.GetTuple(FG, "mIntValues", id) is not null) { doc.SetTuple(FG, "mIntValues", id, value); any = true; }
                    if (doc.Get(SG, id) is not null) { doc.Set(SG, id, value); any = true; }
                    if (!any) throw new AdapterFormatException($"{def.Label} is not present in this settings file");
                    break;
            }
        }
        FileBackup.WriteAtomic(path, doc.ToBytes());
    }

    public void Restore(AdapterBackup backup) => FileBackup.Restore(backup);

    public string CurrentFingerprint() => ConfigPath() is string p ? FileBackup.Sha256(p) : "missing";
}
