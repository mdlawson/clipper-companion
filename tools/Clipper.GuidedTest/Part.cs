using System.Text.Json;
using Clipper.Core;

namespace Clipper.GuidedTest;

/// <summary>One thing that the guided test changes and puts back. Its file on disk says that it still has to be put back.</summary>
public abstract class Part(Guide guide, string markName)
{
    private readonly string _markPath = Path.Combine(guide.Folder, markName);

    protected Guide Guide => guide;

    public bool MustPutBack => File.Exists(_markPath);

    /// <summary>True when a real keyboard refuses all of it.</summary>
    public abstract bool IsRefused { get; }

    /// <summary>Tries everything and puts it back. Returns false when the parts after this one must not be tried.</summary>
    public abstract bool TryEverything();

    /// <summary>Puts back what was there, after a yes, and compares it with the backup. Returns true when all is as it was.</summary>
    public abstract bool PutBack();

    /// <summary>Written before the first save.</summary>
    protected void Mark<T>(T original)
    {
        using var file = new FileStream(_markPath, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, original);
        file.Flush(flushToDisk: true);
    }

    protected T ReadMark<T>()
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(_markPath)) ?? throw new JsonException();
        }
        catch (JsonException e)
        {
            throw new IOException($"{_markPath} can't be read. The backups are in the same folder.", e);
        }
    }

    /// <summary>Only after the keyboard was read again and compared with the backup.</summary>
    protected void ClearMark() => File.Delete(_markPath);

    protected static Backup Load(string path) => Backup.Parse(File.ReadAllText(path));
}
