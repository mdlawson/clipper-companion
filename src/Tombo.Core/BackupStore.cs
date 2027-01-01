using Tombo.Formats;

namespace Tombo.Core;

public enum BackupReason
{
    /// <summary>Made by this app before it changed something on the keyboard. Only these are ever removed automatically.</summary>
    BeforeSave,
    ByHand,
    CopiedIn,
}

/// <param name="Problem">Why the file can't be opened, or null.</param>
public sealed record StoredBackup(string Path, DateTimeOffset CreatedAt, BackupReason Reason, IReadOnlyList<string> ProfileNames, string? Problem);

/// <summary>
/// The backups in the app's own folder. The first word of a file's name says why it was made, because the file itself doesn't.
/// </summary>
/// <param name="unfinished">Backups that a save that was cut off still needs are never deleted.</param>
public sealed class BackupStore(string folder, UnfinishedSaves unfinished)
{
    public const int AutomaticToKeep = 20;
    internal const string AutomaticPrefix = "before-save-";
    internal const string FullPrefix = AutomaticPrefix + "full-";
    internal const string ManualPrefix = "tombo-backup-";
    private const string OldManualPrefix = "clipper-backup-"; // from before the app was called Tombo
    private const string CopiedPrefix = "copied-";

    public string Folder { get; } = folder;

    /// <summary>
    /// Whether a backup before a save already has every file on the keyboard. The others only have what the profiles and settings use.
    /// </summary>
    internal static bool HasFull(string folder, KeyboardModel model) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, FullPrefixOf(model) + "2*.json").Any(); // the year follows

    /// <summary>A backup of one kind of keyboard says nothing about another.</summary>
    internal static string FullPrefixOf(KeyboardModel model) => model == KeyboardModel.Clipper ? FullPrefix : $"{FullPrefix}{model.ShortName}-";

    /// <summary>Keeps a backup that the person asked for.</summary>
    public string AddByHand(Backup backup) => backup.Save(Folder);

    /// <summary>The newest first. A file that can't be read is listed with its problem.</summary>
    public IReadOnlyList<StoredBackup> List() =>
        !Directory.Exists(Folder) ? [] : [.. Directory.GetFiles(Folder, "*.json").Select(Read).OfType<StoredBackup>().OrderByDescending(backup => backup.CreatedAt).ThenByDescending(backup => backup.Path, StringComparer.Ordinal)];

    /// <summary>
    /// Deletes automatic backups except the newest <see cref="AutomaticToKeep"/>, the oldest one, any that is still needed, and any that can't be read.
    /// </summary>
    public void Prune()
    {
        if (unfinished.NeededBackups() is not { } needed)
        {
            return; // it isn't known which ones are needed
        }

        StoredBackup[] automatic = [.. List().Where(backup => backup.Reason == BackupReason.BeforeSave && backup.Problem is null)];
        foreach (StoredBackup backup in automatic.Skip(AutomaticToKeep).SkipLast(1).Where(backup => !needed.Contains(Path.GetFullPath(backup.Path))))
        {
            File.Delete(backup.Path);
        }
    }

    /// <exception cref="InvalidOperationException">A save that was cut off still needs it, or it is not in this folder.</exception>
    public void Delete(StoredBackup backup)
    {
        string path = Path.GetFullPath(backup.Path);
        if (!string.Equals(Path.GetDirectoryName(path), Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This backup is not in the app's folder.");
        }

        if (unfinished.NeededBackups()?.Contains(path) != false)
        {
            throw new InvalidOperationException("A save that was cut off still needs this backup. Put the old version back or save the profile again first.");
        }

        File.Delete(path);
    }

    /// <summary>Backups in another folder, such as Documents, that were not copied in yet.</summary>
    public IReadOnlyList<string> FindOutside(string outside)
    {
        if (!Directory.Exists(outside))
        {
            return [];
        }

        try
        {
            return [.. Directory.GetFiles(outside, ManualPrefix + "*.json").Concat(Directory.GetFiles(outside, OldManualPrefix + "*.json")).Where(path => !File.Exists(CopyPath(path)))];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Copies backups in and leaves the originals as they are. Returns how many could not be read as a backup.</summary>
    public int CopyIn(IEnumerable<string> paths)
    {
        Directory.CreateDirectory(Folder);
        int failed = 0;
        foreach (string path in paths)
        {
            string partial = Path.Combine(Folder, $".{Guid.NewGuid():n}.tmp");
            try
            {
                byte[] contents = File.ReadAllBytes(path);
                File.WriteAllBytes(partial, contents);
                _ = Backup.Parse(File.ReadAllText(partial));
                File.Move(partial, CopyPath(path), overwrite: false);
            }
            catch (InvalidDataException)
            {
                failed++;
            }
            finally
            {
                File.Delete(partial);
            }
        }

        return failed;
    }

    private string CopyPath(string path) => Path.Combine(Folder, CopiedPrefix + Path.GetFileName(path));

    private static StoredBackup? Read(string path)
    {
        string name = Path.GetFileName(path);
        BackupReason reason = name.StartsWith(AutomaticPrefix, StringComparison.OrdinalIgnoreCase) ? BackupReason.BeforeSave
            : name.StartsWith(CopiedPrefix, StringComparison.OrdinalIgnoreCase) ? BackupReason.CopiedIn : BackupReason.ByHand;
        try
        {
            Backup backup = Backup.Parse(File.ReadAllText(path));
            string[] names = [.. Formats.ProfileReader.ReadAll(backup.Files, backup.Model).Select((entry, i) => entry.Profile?.Name ?? $"Profile {i + 1}")];
            return new StoredBackup(path, backup.CreatedAt, reason, names, null);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null; // deleted meanwhile
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new StoredBackup(path, File.GetLastWriteTimeUtc(path), reason, [], e.Message);
        }
    }
}
