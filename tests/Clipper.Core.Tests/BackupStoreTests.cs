using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class BackupStoreTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly UnfinishedSaves _unfinished;
    private readonly BackupStore _store;
    private readonly Backup _backup;

    public BackupStoreTests()
    {
        _unfinished = new UnfinishedSaves(Path.Combine(_root, "state"));
        _store = new BackupStore(Path.Combine(_root, "Backups"), _unfinished);
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles());
        _backup = BackupReader.Read(session);
    }

    private string Documents => Path.Combine(_root, "Documents");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TheListSaysWhenWhyAndWhichProfiles()
    {
        Assert.Empty(_store.List());
        Add(1);
        _store.AddByHand(_backup with { CreatedAt = Start.AddHours(2) });
        File.WriteAllText(Path.Combine(_store.Folder, "clipper-backup-broken.json"), "{");

        IReadOnlyList<StoredBackup> list = _store.List();
        StoredBackup[] good = [.. list.Where(backup => backup.Problem is null)];
        Assert.Equal([(Start.AddHours(2), BackupReason.ByHand), (Start.AddHours(1), BackupReason.BeforeSave)], good.Select(backup => (backup.CreatedAt, backup.Reason)));
        Assert.All(good, backup => Assert.Equal(["Everyday", "Café 日本", "Games"], backup.ProfileNames));
        Assert.Single(list, backup => backup.Problem is not null);
    }

    [Fact]
    public void OnlyOldAutomaticBackupsAreRemoved()
    {
        string[] automatic = [.. Enumerable.Range(0, 26).Select(Add)];
        string byHand = _store.AddByHand(_backup with { CreatedAt = Start.AddDays(-9) });
        string broken = Path.Combine(_store.Folder, "before-save-broken.json");
        File.WriteAllText(broken, "{");
        Directory.CreateDirectory(Documents);
        string outside = (_backup with { CreatedAt = Start.AddDays(-8) }).Save(Documents);
        _store.CopyIn([outside]);
        _unfinished.Mark(new UnfinishedSave(28100, automatic[3], Start), KeyboardModel.Clipper);

        _store.Prune();

        string[] left = Directory.GetFiles(_store.Folder);
        Assert.Equal([automatic[0], automatic[3], .. automatic[6..]], automatic.Where(left.Contains)); // the oldest, the needed one and the newest 20
        Assert.Contains(byHand, left);
        Assert.Contains(broken, left);
        Assert.Equal(22 + 3, left.Length);
        Assert.True(File.Exists(outside));

        _unfinished.Clear(28100, KeyboardModel.Clipper);
        _store.Prune();
        Assert.False(File.Exists(automatic[3]));
        _store.Prune();
        Assert.Equal(21 + 3, Directory.GetFiles(_store.Folder).Length);
    }

    [Fact]
    public void NothingIsRemovedWhenItIsNotKnownWhatIsNeeded()
    {
        for (int i = 0; i < 25; i++)
        {
            Add(i);
        }

        Directory.CreateDirectory(Path.Combine(_root, "state"));
        File.WriteAllText(Path.Combine(_root, "state", "unfinished-save-28100.json"), "{");
        _store.Prune();
        Assert.Equal(25, _store.List().Count);
        Assert.Throws<InvalidOperationException>(() => _store.Delete(_store.List()[0]));
    }

    [Fact]
    public void ABackupThatIsNeededOrElsewhereCantBeDeleted()
    {
        string needed = Add(1), other = Add(2);
        _unfinished.Mark(new UnfinishedSave(28100, needed, Start), KeyboardModel.Clipper);
        Assert.Throws<InvalidOperationException>(() => _store.Delete(_store.List().Single(backup => backup.Path == needed)));
        _store.Delete(_store.List().Single(backup => backup.Path == other));
        Assert.Equal([needed], _store.List().Select(backup => backup.Path));

        Directory.CreateDirectory(Documents);
        string outside = _backup.Save(Documents);
        Assert.Throws<InvalidOperationException>(() => _store.Delete(new StoredBackup(outside, Start, BackupReason.ByHand, [], null)));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void CopyingInLeavesTheOriginals()
    {
        Assert.Empty(_store.FindOutside(Documents));
        Directory.CreateDirectory(Documents);
        string good = _backup.Save(Documents), bad = Path.Combine(Documents, "clipper-backup-bad.json");
        File.WriteAllText(bad, "{}");
        File.WriteAllText(Path.Combine(Documents, "letter.json"), "{}");
        byte[] contents = File.ReadAllBytes(good);
        Assert.Equal(new HashSet<string> { bad, good }, [.. _store.FindOutside(Documents)]);

        Assert.Equal(1, _store.CopyIn(_store.FindOutside(Documents)));

        Assert.Equal(contents, File.ReadAllBytes(good));
        Assert.Equal(3, Directory.GetFiles(Documents).Length);
        StoredBackup copy = Assert.Single(_store.List());
        Assert.Equal((BackupReason.CopiedIn, Backup.Parse(_backup.ToJson()).CreatedAt), (copy.Reason, copy.CreatedAt));
        Assert.Equal(contents, File.ReadAllBytes(copy.Path));
        Assert.Equal([bad], _store.FindOutside(Documents));
        Assert.Single(Directory.GetFiles(_store.Folder)); // no half files
    }

    [Fact]
    public void ABackupBeforeASaveIsMarkedAsAutomatic()
    {
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles());
        VerifiedBackup backup = VerifiedBackup.Create(session, _store.Folder, 28100, SimulatedKeyboard.WithSampleProfiles().Files[28100], null);
        Assert.Equal((backup.Path, BackupReason.BeforeSave), (_store.List()[0].Path, _store.List()[0].Reason));
    }

    private string Add(int hours) => (_backup with { CreatedAt = Start.AddHours(hours) }).Save(_store.Folder, BackupStore.AutomaticPrefix);
}
