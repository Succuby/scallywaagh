using System.Security.Cryptography;
using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

internal static class FileBackup
{
    public static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    public static AdapterBackup Create(string source, string backupFolder)
    {
        Directory.CreateDirectory(backupFolder);
        var dest = Path.Combine(backupFolder, Path.GetFileName(source));
        File.Copy(source, dest, overwrite: false);
        var hash = Sha256(source);
        if (Sha256(dest) != hash) throw new IOException("Backup copy does not match the original.");
        return new AdapterBackup("file", source, dest, hash, []);
    }

    public static void Restore(AdapterBackup b)
    {
        if (b.BackupFile is null || !File.Exists(b.BackupFile)) throw new IOException("Backup file is missing.");
        WriteAtomic(b.OriginalLocation, File.ReadAllBytes(b.BackupFile));
        if (b.Sha256 is not null && Sha256(b.OriginalLocation) != b.Sha256) throw new IOException("Restored file does not match the backup.");
    }

    /// <summary>Temp file in the same folder, then replace. Refuses read-only files instead of clearing the flag.</summary>
    public static void WriteAtomic(string path, byte[] bytes)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.IsReadOnly)
            throw new UnauthorizedAccessException("The config file is read-only. ScallyWaagh! does not change file protection; clear the read-only flag yourself if you want changes applied.");
        var tmp = path + ".scallywaagh.tmp";
        File.WriteAllBytes(tmp, bytes);
        if (info.Exists) File.Replace(tmp, path, null, ignoreMetadataErrors: true);
        else File.Move(tmp, path);
    }
}
