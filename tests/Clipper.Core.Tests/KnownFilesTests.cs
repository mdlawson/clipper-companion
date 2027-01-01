using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>Changes that make their backup from what the app read before, so that nobody waits for it.</summary>
public sealed class KnownFilesTests : IDisposable
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = SimulatedKeyboard.WithSampleProfiles();
    private readonly KeyboardInfo _info;
    private readonly Backup _before;

    public KnownFilesTests()
    {
        using (KeyboardSession session = KeyboardSession.Start(_keyboard))
        {
            VerifiedBackup.Create(session, Path.Combine(_folder, "Backups")); // so none of these is the first one
            _info = KeyboardInfo.Read(session);
            _before = BackupReader.ReadInUse(session);
        }

        _keyboard.Requests.Clear();
    }

    private string Backups => Path.Combine(_folder, "Backups");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("profile")]
    [InlineData("settings")]
    [InlineData("create")]
    [InlineData("delete")]
    public void TheBackupHasEverythingInUseWithoutReadingItAgain(string kind)
    {
        (string? problem, string? path) = Change(kind);

        Assert.Null(problem);
        AssertSame(_before, Backup.Parse(File.ReadAllText(path!)));
        int opened = _keyboard.Requests.TakeWhile(r => !(r[3] == Command.Set && r[4] == 3 && r[6] == 2)).Count(r => r[3] == Command.Open);
        Assert.True(opened <= 150, $"{opened} files opened"); // a full backup opens more than 2000
        Assert.DoesNotContain(Directory.GetFiles(Backups, BackupStore.FullPrefix + "*").Skip(1), _ => true);
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("settings")]
    [InlineData("create")]
    [InlineData("delete")]
    public void AnotherProfileThatChangedMeanwhileIsReadAgain(string kind)
    {
        byte[] changed = [.. _keyboard.Files[Everyday]];
        changed[32] ^= 0x20; // the first letter of its name
        _keyboard.Files[Everyday] = changed;

        (string? problem, string? path) = Change(kind);

        Assert.Null(problem);
        Assert.Equal(changed, Backup.Parse(File.ReadAllText(path!)).Files[Everyday]);
    }

    [Fact]
    public void TheProfileThatChangesIsAlwaysReadAgain()
    {
        ushort lighting = FileReferences.LightingListId(_keyboard.Files[Games])!.Value;
        _keyboard.Files[lighting] = [0x69, 0x6c, 0, 0];

        (string? problem, string? path) = Change("delete");

        Assert.Null(problem);
        Assert.Equal([0x69, 0x6c, 0, 0], Backup.Parse(File.ReadAllText(path!)).Files[lighting]);
    }

    [Fact]
    public void WithoutAFullBackupTheFirstOneIsFull()
    {
        Directory.Delete(Backups, recursive: true);
        Assert.Null(Change("settings").Problem);
        Assert.True(BackupStore.HasFull(Backups, KeyboardModel.Clipper));
    }

    [Fact]
    public void UnknownFilesInTheWayOfANewProfileAreBackedUpFirst()
    {
        byte[] unknown = [9, 8, 7];
        for (ushort id = 29550; id < 30500; id += SaveGuard.BankSize)
        {
            _keyboard.Files[id] = unknown; // only when every free bank has some are they removed
        }

        (string? problem, string? path) = Change("create");

        Assert.Null(problem);
        ushort[] removed = [.. Enumerable.Range(0, SaveGuard.BankCount).Select(i => (ushort)(29550 + (i * SaveGuard.BankSize))).Where(id => !_keyboard.Files.ContainsKey(id))];
        Assert.NotEmpty(removed);
        Assert.All(removed, id => Assert.Equal(unknown, Backup.Parse(File.ReadAllText(path!)).Files[id]));
    }

    [Fact]
    public void TheProfileInUseIsReadWithFewRequests()
    {
        Assert.Equal(0, KeyboardInfo.ReadActiveProfile(_keyboard));
        Assert.Equal(3, _keyboard.Requests.Count); // start, one property, end
        _keyboard.SwitchProfile(2);
        Assert.Equal(2, KeyboardInfo.ReadActiveProfile(_keyboard));
        Assert.Null(_keyboard.ActiveSession);
    }

    private static void AssertSame(Backup expected, Backup actual)
    {
        Assert.Empty(actual.Problems);
        Assert.Equal(expected.Files.Keys.Order(), actual.Files.Keys.Order());
        Assert.All(expected.Files, file => Assert.Equal(file.Value, actual.Files[file.Key]));
        Assert.Equal(expected.Properties.Keys.Order(), actual.Properties.Keys.Order());
        Assert.All(expected.Properties, property => Assert.Equal(property.Value, actual.Properties[property.Key]));
    }

    private (string? Problem, string? Path) Change(string kind)
    {
        var unfinished = new UnfinishedSaves(Path.Combine(_folder, "State"));
        var list = new ProfileListSaver(_keyboard, Backups, unfinished, () => []) { Wait = _ => { } };
        if (kind == "profile")
        {
            var edits = new ProfileEdits(Read(Café));
            edits.SetColour([4], "#123456");
            SaveResult saved = new ProfileSaver(_keyboard, Backups, Path.Combine(_folder, "State"), () => []) { Wait = _ => { } }
                .Save(new SaveApproval(Café, edits.Original.Raw, edits.Original, edits.Build()), null, _info.Files);
            return (saved.Problem, saved.BackupPath);
        }

        if (kind == "settings")
        {
            var approval = new SettingsApproval(_info.Stored, _info.Stored.Board! with { Brightness = 30 }, _info.Stored.Game);
            SettingsResult saved = new SettingsSaver(_keyboard, Backups, () => []) { Wait = _ => { } }.Save(approval, null, _info.Files);
            return (saved.Problem, saved.BackupPath);
        }

        ProfileListChange change = kind == "create"
            ? ProfileListChange.Create([.. _keyboard.Files[15]], NewProfiles.Copy(Read(Café), "Copy"))
            : ProfileListChange.Delete([.. _keyboard.Files[15]], Games, [.. _keyboard.Files[Games]]);
        ListResult result = list.Save(new ListApproval(change), null, _info.Files);
        return (result.Problem, result.BackupPath);
    }

    private StoredProfile Read(ushort id) => StoredProfile.Collect(_info.Files[id], part => _info.Files.GetValueOrDefault(part), KeyboardModel.Clipper.Iso);
}
