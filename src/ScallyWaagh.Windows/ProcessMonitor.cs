using System.Diagnostics;
using System.Text;
using ScallyWaagh.Core;
using static ScallyWaagh.Windows.Native;

namespace ScallyWaagh.Windows;

/// <summary>Detects whether a game is running, by known process names or by an executable inside the install folder.</summary>
public sealed class ProcessMonitor : IProcessMonitor
{
    public bool IsRunning(GameInstallation game, IReadOnlyList<string> knownProcessNames)
    {
        try
        {
            var names = new HashSet<string>(knownProcessNames.Select(n => Path.GetFileNameWithoutExtension(n)), StringComparer.OrdinalIgnoreCase);
            if (game.ExecutablePath is not null) names.Add(Path.GetFileNameWithoutExtension(game.ExecutablePath));
            var install = GameInstallation.NormalizePath(game.InstallPath) + "\\";

            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    var path = ImagePath(p.Id);
                    if (path is not null ? GameInstallation.NormalizePath(path).StartsWith(install, StringComparison.Ordinal) : names.Contains(p.ProcessName)) return true;
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Process check failed; treating game as running (fail closed)", ex);
            return true;
        }
    }

    public sealed record ProcessEntry(string Name, string? NormalizedPath);

    /// <summary>One pass over all processes, reused to check every game in the library.</summary>
    public static IReadOnlyList<ProcessEntry> Snapshot()
    {
        var list = new List<ProcessEntry>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                var path = ImagePath(p.Id);
                list.Add(new ProcessEntry(p.ProcessName, path is null ? null : GameInstallation.NormalizePath(path)));
            }
        }
        return list;
    }

    public static bool IsRunningIn(IReadOnlyList<ProcessEntry> snapshot, GameInstallation game, IReadOnlyList<string> knownProcessNames)
    {
        var names = new HashSet<string>(knownProcessNames.Select(n => Path.GetFileNameWithoutExtension(n)), StringComparer.OrdinalIgnoreCase);
        if (game.ExecutablePath is not null) names.Add(Path.GetFileNameWithoutExtension(game.ExecutablePath));
        var install = GameInstallation.NormalizePath(game.InstallPath) + "\\";
        // When Windows tells us where a process runs from, the folder decides (two games can both be called Wow.exe).
        // The name is only used when the location cannot be read.
        return snapshot.Any(p => p.NormalizedPath is not null ? p.NormalizedPath.StartsWith(install, StringComparison.Ordinal) : names.Contains(p.Name));
    }

    public static string? ImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }
}
