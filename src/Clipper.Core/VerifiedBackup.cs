namespace Clipper.Core;

/// <summary>A backup of everything a save can affect, saved to disk and read back. Nothing can be written to a keyboard without one.</summary>
internal sealed class VerifiedBackup
{
    private VerifiedBackup(string path, Backup contents) => (Path, Contents) = (path, contents);

    public string Path { get; }

    public Backup Contents { get; }

    /// <exception cref="IOException">The backup could not be saved, or the file doesn't hold what was read.</exception>
    /// <exception cref="KeyboardException">Part of the keyboard could not be read.</exception>
    public static VerifiedBackup Create(KeyboardSession session, string folder, ushort profileId, byte[] profile, IProgress<BackupProgress>? progress, bool isFull = true)
    {
        return Create(session, folder, progress, backup => backup.Files.GetValueOrDefault(profileId)?.SequenceEqual(profile) == true
            ? null : "The profile was changed by something else. Refresh, then try again.", isFull);
    }

    /// <param name="isFull">False for only the profiles, their files and the settings, which is much faster.</param>
    /// <param name="findProblem">Checks what was read before it is saved. Returns why it is no good, or null.</param>
    public static VerifiedBackup Create(KeyboardSession session, string folder, IProgress<BackupProgress>? progress = null, Func<Backup, string?>? findProblem = null, bool isFull = true)
    {
        Backup backup = isFull ? BackupReader.Read(session, progress) : BackupReader.ReadInUse(session, progress);
        if (backup.Problems.Count > 0)
        {
            throw new KeyboardException($"The backup is not complete: {backup.Problems[0]}");
        }

        if (findProblem?.Invoke(backup) is { } problem)
        {
            throw new KeyboardException(problem);
        }

        string path = backup.Save(folder, isFull ? BackupStore.FullPrefix : BackupStore.AutomaticPrefix);
        try
        {
            if (Backup.Parse(File.ReadAllText(path)).ToJson() != backup.ToJson())
            {
                throw new IOException("The saved backup does not hold what was read.");
            }
        }
        catch (InvalidDataException e)
        {
            throw new IOException("The saved backup can't be read back.", e);
        }

        return new VerifiedBackup(path, backup);
    }
}
