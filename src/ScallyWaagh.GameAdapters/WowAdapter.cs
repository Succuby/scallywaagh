using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

/// <summary>
/// Line-preserving editor for World of Warcraft's WTF\Config.wtf (one <c>SET key "value"</c> per line).
/// Keys are matched case-insensitively like the game does; only values of existing keys are changed.
/// </summary>
public sealed class WtfDocument
{
    static readonly Regex Line = new(@"^SET\s+(\S+)\s+""(.*)""\s*$", RegexOptions.CultureInvariant);
    readonly List<string> _lines;
    readonly string _newline;
    readonly bool _trailing;
    readonly byte[] _preamble;

    WtfDocument(List<string> lines, string newline, bool trailing, byte[] preamble) { _lines = lines; _newline = newline; _trailing = trailing; _preamble = preamble; }

    public static WtfDocument Parse(byte[] bytes)
    {
        var preamble = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[..3] : [];
        var text = new UTF8Encoding(false).GetString(bytes, preamble.Length, bytes.Length - preamble.Length);
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var trailing = text.EndsWith('\n');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (trailing) lines.RemoveAt(lines.Count - 1);
        foreach (var l in lines)
            if (l.Trim().Length > 0 && !Line.IsMatch(l)) throw new AdapterFormatException("Config.wtf contains a line that is not a SET line");
        if (!lines.Any(l => Line.IsMatch(l))) throw new AdapterFormatException("Config.wtf has no settings");
        return new WtfDocument(lines, newline, trailing, preamble);
    }

    int Find(string key) => _lines.FindIndex(l => Line.Match(l) is { Success: true } m && m.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase));

    public string? Get(string key) => Find(key) is var i and >= 0 ? Line.Match(_lines[i]).Groups[2].Value : null;

    public void Set(string key, string value)
    {
        if (value.Contains('"') || value.Contains('\n')) throw new AdapterFormatException("Invalid value");
        var i = Find(key);
        if (i < 0) throw new AdapterFormatException($"{key} is not in Config.wtf");
        var m = Line.Match(_lines[i]);
        var g = m.Groups[2];
        _lines[i] = _lines[i][..g.Index] + value + _lines[i][(g.Index + g.Length)..];
    }

    public byte[] ToBytes() => [.. _preamble, .. new UTF8Encoding(false).GetBytes(string.Join(_newline, _lines) + (_trailing ? _newline : ""))];
}

/// <summary>
/// World of Warcraft (Config.wtf). Verified against Battle.net "World of Warcraft Forever" (product wowf, client 1.60). Only keys already present in the file are written; raid/battleground
/// settings, account, realm and sound lines are never touched.
/// </summary>
public sealed class WowAdapter : IGameAdapter
{
    readonly GameInstallation _game;
    readonly string _config;

    public WowAdapter(GameInstallation game, string? configOverride = null)
    {
        _game = game;
        _config = configOverride ?? Path.Combine(game.InstallPath, "WTF", "Config.wtf");
    }

    /// <summary>
    /// Editions whose Config.wtf values were checked against the levels below. The Firestorm (BfA 8.x) client stores the same keys on a
    /// different scale (e.g. shadows 0-6 as floats), so it is deliberately not supported and gets the manual checklist instead.
    /// </summary>
    public static readonly HashSet<string> VerifiedProducts = new(StringComparer.OrdinalIgnoreCase) { "wowf" };

    public static bool IsWow(GameInstallation g) => g.Source == "Battle.net" && g.ExternalId is not null && VerifiedProducts.Contains(g.ExternalId);

    public string AdapterId => "wow-config-wtf";
    public string AdapterVersion => "1.0.0";
    public string GameName => _game.Name;
    public string VerifiedAgainst => "World of Warcraft Forever 1.60 (Battle.net), WTF\\Config.wtf";
    public IReadOnlyList<string> ProcessNames => ["Wow", "WowClassic", "WowB", "WowT", "Wow-64"];

    public IReadOnlyList<string> Notes =>
    [
        "WoW saves Config.wtf when it exits, so changes are only written while the game is closed (and kept after you start it).",
        "Only the normal graphics settings are changed. Raid & Battleground settings (raidGraphics…), account, realm, sound and interface lines are left exactly as they are.",
        "A setting missing from your Config.wtf means WoW uses its default; ScallyWaagh! does not add it. Change it once in WoW's options and it becomes editable here.",
        "WoW has no motion blur, film grain or chromatic aberration options. Glow (bloom) and sun shafts are handled when they are in your file.",
    ];

    static List<SettingOption> Levels(params string[] labels) => labels.Select((l, i) => new SettingOption(i.ToString(CultureInfo.InvariantCulture), l)).ToList();
    static List<SettingOption> Range(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => new SettingOption(i.ToString(CultureInfo.InvariantCulture), i.ToString(CultureInfo.InvariantCulture))).ToList();
    static readonly SettingOption[] OnOff = [new("0", "Off"), new("1", "On")];

    public IReadOnlyList<SettingDefinition> Settings { get; } =
    [
        new("GxFullscreenResolution", "Output resolution", "Full-screen resolution. Kept at your Windows desktop mode by default.", SettingRole.OutputResolution,
            new[] { "1920x1080", "2560x1080", "2560x1440", "3440x1440", "3840x1600", "3840x2160", "5120x1440", "5120x2160" }.Select(r => new SettingOption(r, r)).ToList(),
            AllowsUnlistedCurrentValue: true),
        new("RenderScale", "Render scale", "Internal render resolution as a share of the output.", SettingRole.RenderScale,
            new[] { 0.5, 0.6, 0.67, 0.77, 0.85, 1.0 }.Select(v => new SettingOption(v.ToString("0.##", CultureInfo.InvariantCulture), $"{v * 100:0}%")).ToList(),
            AllowsUnlistedCurrentValue: true),
        new("maxFPS", "Max foreground FPS", "Frame rate limit while WoW is the active window.", SettingRole.FpsCap,
            [new("30", "30 FPS"), new("60", "60 FPS"), new("90", "90 FPS"), new("120", "120 FPS"), new("144", "144 FPS"), new("165", "165 FPS"),
             new("240", "240 FPS"), new("0", "Unlimited")], AllowsUnlistedCurrentValue: true),
        new("vsync", "Vertical sync", "Syncs frames to the display refresh.", SettingRole.VSync, OnOff),
        new("graphicsTextureResolution", "Texture resolution", "Texture sharpness. Costs VRAM, little FPS.", SettingRole.Textures, Levels("Low", "Fair", "High")),
        new("textureFilteringMode", "Texture filtering", "Sharpness of textures at an angle. Cheap on modern GPUs.", SettingRole.Textures,
            Levels("Bilinear", "Trilinear", "2x Anisotropic", "4x Anisotropic", "8x Anisotropic", "16x Anisotropic")),
        new("graphicsShadowQuality", "Shadow quality", "Shadow resolution and distance. Expensive.", SettingRole.Shadows, Levels("Low", "Fair", "Good", "High", "Ultra", "Ultra High")),
        new("graphicsSSAO", "SSAO", "Ambient occlusion (soft contact shadows).", SettingRole.AmbientOcclusion, Levels("Disabled", "Low", "Good", "High", "Ultra")),
        new("graphicsLiquidDetail", "Liquid detail", "Water quality and reflections.", SettingRole.Reflections, Levels("Low", "Fair", "Good", "High")),
        new("graphicsParticleDensity", "Particle density", "Spell and environment particles.", SettingRole.EffectsQuality,
            [new("1", "Low"), new("2", "Fair"), new("3", "Good"), new("4", "High"), new("5", "Ultra")]),
        new("graphicsDepthEffects", "Depth effects", "Depth-based effects like heat haze.", SettingRole.PostProcess, Levels("Disabled", "Low", "Good", "High")),
        new("graphicsComputeEffects", "Compute effects", "GPU-computed lighting and volumetric fog.", SettingRole.Lighting, Levels("Disabled", "Low", "Good", "High", "Ultra")),
        new("graphicsOutlineMode", "Outline mode", "Outlines on targets and quest objects.", SettingRole.EffectsQuality, Levels("Disabled", "Good", "High")),
        new("graphicsProjectedTextures", "Projected textures", "Spell effects drawn onto the ground.", SettingRole.Lighting, OnOff),
        new("graphicsViewDistance", "View distance", "How far the world is drawn. Uses CPU and GPU.", SettingRole.ViewDistance, Range(1, 10)),
        new("graphicsEnvironmentDetail", "Environment detail", "Detail of buildings and terrain objects.", SettingRole.Detail, Range(1, 10)),
        new("graphicsGroundClutter", "Ground clutter", "Grass and small ground objects.", SettingRole.Foliage, Range(1, 10)),
        new("graphicsSunshafts", "Sun shafts", "Light beams through trees and fog.", SettingRole.Effect, Levels("Disabled", "Low", "High"), "sun-shafts", EffectOnValue: "2", EffectOffValue: "0"),
        new("ffxGlow", "Glow", "Bloom-style glow around bright areas.", SettingRole.Effect, OnOff, "bloom", EffectOnValue: "1", EffectOffValue: "0"),
    ];

    public bool Matches(GameInstallation game) => game.Id == _game.Id;

    public AdapterProbe Probe()
    {
        if (!File.Exists(_config)) return new(false, "", "WoW has not saved its settings yet. Start the game once, then rescan.");
        try { Load(); return new(true, _config, "Verified settings file found."); }
        catch (AdapterFormatException ex) { return new(false, _config, $"Unexpected Config.wtf format: {ex.Message}. No changes will be made."); }
    }

    WtfDocument Load() => File.Exists(_config) ? WtfDocument.Parse(File.ReadAllBytes(_config)) : throw new AdapterFormatException("Config.wtf not found");

    public IReadOnlyDictionary<string, string?> ReadCurrent()
    {
        var doc = Load();
        var r = new Dictionary<string, string?>();
        foreach (var s in Settings)
        {
            var v = doc.Get(s.Id);
            if (s.Id == "maxFPS" && v is not null && doc.Get("useMaxFPS") == "0") v = "0";
            if (s.Role == SettingRole.RenderScale && v is not null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                v = s.Options.FirstOrDefault(o => Math.Abs(double.Parse(o.Value, CultureInfo.InvariantCulture) - d) < 0.006)?.Value ?? v;
            r[s.Id] = v;
        }
        return r;
    }

    public AdapterBackup CreateBackup(string backupFolder) => FileBackup.Create(_config, backupFolder);

    public void Write(IReadOnlyDictionary<string, string> changes)
    {
        var doc = Load();
        foreach (var (id, value) in changes)
        {
            var def = Settings.FirstOrDefault(s => s.Id == id) ?? throw new AdapterFormatException($"Unknown setting {id}");
            if (doc.Get(id) is null) throw new AdapterFormatException($"{def.Label} is not in this Config.wtf");
            if (id == "maxFPS")
            {
                var hasToggle = doc.Get("useMaxFPS") is not null;
                if (value == "0")
                {
                    if (!hasToggle) throw new AdapterFormatException("This WoW version has no 'unlimited' switch in Config.wtf");
                    doc.Set("useMaxFPS", "0");
                    continue;
                }
                if (hasToggle) doc.Set("useMaxFPS", "1");
            }
            doc.Set(id, value);
        }
        FileBackup.WriteAtomic(_config, doc.ToBytes());
    }

    public void Restore(AdapterBackup backup) => FileBackup.Restore(backup);

    public string CurrentFingerprint() => File.Exists(_config) ? FileBackup.Sha256(_config) : "missing";
}
