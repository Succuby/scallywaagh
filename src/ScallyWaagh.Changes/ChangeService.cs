using ScallyWaagh.Core;

namespace ScallyWaagh.Changes;

public enum ChangeStatus { Applied, RolledBack, Restored, Failed }

/// <summary>Manifest for one apply (PRD FR-05): what was there before, what was written, and where the backup is.</summary>
public sealed record BackupRecord(
    string Id,
    string GameId,
    string GameName,
    string AdapterId,
    string AdapterVersion,
    DateTimeOffset CreatedAt,
    AdapterBackup Backup,
    Dictionary<string, string?> Before,
    Dictionary<string, string> Applied,
    Dictionary<string, string> Labels,
    string FingerprintAfter,
    ChangeStatus Status,
    string? Note = null,
    DateTimeOffset? RestoredAt = null,
    string? GameVersion = null);

public sealed record ChangeResult(bool Success, string Message, BackupRecord? Record = null, bool NeedsConfirmation = false);

public sealed class HistoryRepository(AppPaths paths)
{
    readonly object _gate = new();

    public List<BackupRecord> Load()
    {
        lock (_gate)
        {
            try { return Json.Read<List<BackupRecord>>(paths.HistoryFile) ?? []; }
            catch { return []; }
        }
    }

    public void Upsert(BackupRecord record)
    {
        lock (_gate)
        {
            var all = Load();
            all.RemoveAll(r => r.Id == record.Id);
            all.Add(record);
            Json.WriteAtomic(paths.HistoryFile, all.OrderByDescending(r => r.CreatedAt).ToList());
        }
    }

    public IReadOnlyList<BackupRecord> ForGame(string gameId) => Load().Where(r => r.GameId == gameId).OrderByDescending(r => r.CreatedAt).ToList();
}

/// <summary>
/// The only code path that writes game settings. Order: validate -> running check -> read -> backup -> running re-check ->
/// write -> read back and compare -> on any failure restore the backup.
/// </summary>
public sealed class ChangeService(AppPaths paths, HistoryRepository history, IProcessMonitor processes)
{
    public ChangeResult Apply(GameInstallation game, IGameAdapter adapter, IReadOnlyDictionary<string, string> changes)
    {
        if (changes.Count == 0) return new(true, "Nothing to change: the game already matches.");

        foreach (var (id, value) in changes)
        {
            var def = adapter.Settings.FirstOrDefault(s => s.Id == id);
            if (def is null) return new(false, $"Refused: '{id}' is not a setting this adapter knows.");
            if (!def.IsValid(value)) return new(false, $"Refused: '{value}' is not a valid value for {def.Label}.");
        }

        if (processes.IsRunning(game, adapter.ProcessNames))
            return new(false, $"{game.Name} is running. Close the game, then apply again. ScallyWaagh! never changes settings of a running game.");

        IReadOnlyDictionary<string, string?> before;
        try { before = adapter.ReadCurrent(); }
        catch (Exception ex) { return new(false, $"Could not read {game.Name}'s settings safely: {ex.Message}. Nothing was changed."); }

        var id2 = $"{DateTime.Now:yyyyMMdd-HHmmss}-{adapter.AdapterId}";
        var folder = Path.Combine(paths.BackupsFolder, id2);
        AdapterBackup backup;
        try { backup = adapter.CreateBackup(folder); }
        catch (Exception ex) { return new(false, $"Backup failed ({ex.Message}), so nothing was changed."); }

        var labels = changes.ToDictionary(c => c.Key, c => adapter.Settings.First(s => s.Id == c.Key).Label);
        BackupRecord Record(ChangeStatus status, string fingerprint, string? note) => new(
            id2, game.Id, game.Name, adapter.AdapterId, adapter.AdapterVersion, DateTimeOffset.Now, backup,
            before.ToDictionary(k => k.Key, k => k.Value), changes.ToDictionary(k => k.Key, k => k.Value), labels, fingerprint, status, note, null, game.Version);

        if (processes.IsRunning(game, adapter.ProcessNames))
            return new(false, $"{game.Name} started while preparing. Nothing was changed.");

        try
        {
            adapter.Write(changes);
            var after = adapter.ReadCurrent();
            var mismatch = changes.Where(c => !after.TryGetValue(c.Key, out var v) || v != c.Value).Select(c => labels[c.Key]).ToList();
            if (mismatch.Count > 0) throw new InvalidOperationException($"read-back did not match for {string.Join(", ", mismatch)}");
            var rec = Record(ChangeStatus.Applied, adapter.CurrentFingerprint(), null);
            history.Upsert(rec);
            Log.Info($"Applied {changes.Count} change(s) to {game.Name} (backup {id2})");
            return new(true, $"Applied {changes.Count} change(s) to {game.Name}. Backup saved.", rec);
        }
        catch (Exception ex)
        {
            string note;
            try { adapter.Restore(backup); note = $"Write failed ({ex.Message}); original settings were restored."; }
            catch (Exception rex) { note = $"Write failed ({ex.Message}) and automatic restore also failed ({rex.Message}). Your backup is in {folder}."; }
            var rec = Record(ChangeStatus.RolledBack, "", note);
            history.Upsert(rec);
            Log.Error($"Apply to {game.Name} rolled back", ex);
            return new(false, note, rec);
        }
    }

    /// <summary>Restores a backup. If the settings changed since we wrote them, asks for confirmation first (force = true).</summary>
    public ChangeResult Restore(GameInstallation game, IGameAdapter adapter, BackupRecord record, bool force = false)
    {
        if (record.AdapterId != adapter.AdapterId) return new(false, "This backup belongs to a different game adapter.");
        if (processes.IsRunning(game, adapter.ProcessNames))
            return new(false, $"{game.Name} is running. Close it, then restore.");
        if (!force && record.Status == ChangeStatus.Applied && adapter.CurrentFingerprint() != record.FingerprintAfter)
            return new(false, "The settings were changed after ScallyWaagh! applied them (probably in the game). Restoring will undo those changes too.", record, NeedsConfirmation: true);
        try
        {
            adapter.Restore(record.Backup);
            var rec = record with { Status = ChangeStatus.Restored, RestoredAt = DateTimeOffset.Now };
            history.Upsert(rec);
            Log.Info($"Restored {game.Name} from {record.Id}");
            return new(true, $"Restored {game.Name}'s settings from {record.CreatedAt:g}.", rec);
        }
        catch (Exception ex)
        {
            return new(false, $"Restore failed: {ex.Message}. The backup is still in {Path.Combine(paths.BackupsFolder, record.Id)}.");
        }
    }

    /// <summary>The oldest backup for this game: its settings before ScallyWaagh! first changed anything.</summary>
    public BackupRecord? Original(string gameId) =>
        history.ForGame(gameId).Where(r => r.Status is ChangeStatus.Applied or ChangeStatus.Restored).OrderBy(r => r.CreatedAt).FirstOrDefault();
}
