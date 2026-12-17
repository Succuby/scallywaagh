using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScallyWaagh.Core;

/// <summary>User-scoped folders (PRD FR-08). Everything stays on this PC.</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScallyWaagh");
    }

    public string Root { get; }
    public string StateFile => Path.Combine(Root, "state.json");
    public string HistoryFile => Path.Combine(Root, "history.json");
    public string BackupsFolder => Path.Combine(Root, "backups");
    public string LogsFolder => Path.Combine(Root, "logs");

    public void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(BackupsFolder);
        Directory.CreateDirectory(LogsFolder);
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Write via a temp file and atomic replace so a crash never leaves half a file.</summary>
    public static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }
}

public sealed class AppStateStore(AppPaths paths)
{
    public AppState Load()
    {
        try
        {
            var s = Json.Read<AppState>(paths.StateFile) ?? new AppState();
            s.Preferences ??= new PersonalPreferences();
            s.Profiles ??= [];
            s.ManualGames ??= [];
            s.ScanFolders ??= [];
            s.Cleanup ??= new();
            s.Cleanup.PinnedApps = new HashSet<string>(s.Cleanup.PinnedApps ?? [], StringComparer.OrdinalIgnoreCase);
            s.Adaptive ??= new();
            s.KnownVersions ??= [];
            return s;
        }
        catch (Exception)
        {
            // A damaged state file must not stop the app; keep it aside for inspection.
            try { File.Copy(paths.StateFile, paths.StateFile + ".damaged", overwrite: true); } catch { }
            return new AppState();
        }
    }

    public void Save(AppState state) => Json.WriteAtomic(paths.StateFile, state);
}

public static class Log
{
    static string? _file;
    static readonly object Gate = new();

    public static void Init(AppPaths paths) => _file = Path.Combine(paths.LogsFolder, $"scallywaagh-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    static void Write(string level, string message)
    {
        if (_file is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_file, $"{DateTime.Now:HH:mm:ss} {level} {Redact(message)}{Environment.NewLine}"); } catch { }
        }
    }

    /// <summary>Redact the user name from paths (PRD FR-08).</summary>
    public static string Redact(string s)
    {
        var user = Environment.UserName;
        return string.IsNullOrEmpty(user) ? s : s.Replace($@"\Users\{user}", @"\Users\<user>", StringComparison.OrdinalIgnoreCase);
    }
}
