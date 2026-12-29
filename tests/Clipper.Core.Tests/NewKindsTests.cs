using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class NewKindsTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte Q = 20;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Remove a line only after the owner's yes to exactly that kind.</summary>
    [Fact]
    public void ARealKeyboardRefusesTheseKinds() => Assert.Equal(
        [
            "macros and typed text",
            "several actions on one key",
            "brightness, Win lock and indicator lights",
            "Game Mode",
            "the polling rate of Game Mode",
            "the polling rate",
            "creating and deleting profiles",
        ],
        NewKinds.Refused);

    /// <summary>Each kind is stopped twice, by the saver and by the connection, whatever the others are.</summary>
    [Fact]
    public void EveryKindOfSettingIsRefusedOnItsOwn()
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredSettings stored = StoredSettings.Read(simulated.Properties, simulated.Files);
        BoardSettings board = stored.Board!;
        GameMode game = stored.Game!;
        (string Kind, BoardSettings Board, GameMode Game)[] all =
        [
            (NewKinds.Board, board with { WinLock = !board.WinLock }, game),
            (NewKinds.GameMode, board, game with { WinLock = !game.WinLock }),
            (NewKinds.GamePollingRate, board, game with { PollingRate = game.PollingRate! with { IsOn = !game.PollingRate.IsOn } }),
            (NewKinds.PollingRate, board with { PollingRate = board.PollingRate == 500 ? 1000 : 500 }, game),
        ];
        var real = new NotSimulated();
        Assert.Equal(NewKinds.Refused, real.RefusedKinds);
        Assert.Empty(simulated.RefusedKinds);
        foreach ((string kind, BoardSettings wantedBoard, GameMode wantedGame) in all)
        {
            Assert.Equal([kind], SettingsPlan.Make(stored, wantedBoard, wantedGame).Kinds);
            SettingsResult result = new SettingsSaver(real, _folder, () => []).Save(new SettingsApproval(stored, wantedBoard, wantedGame));
            Assert.Equal((SettingsOutcome.NothingWritten, 0), (result.Outcome, real.TimesOpened));
            Assert.Contains(kind, Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, wantedBoard, wantedGame))).Message);
        }

        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, board, game)));
        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForList(new RealTransport(), new ListApproval(ProfileListChange.Delete([], 1, []))));
    }

    [Theory]
    [InlineData(AssignmentKind.Macro, true)]
    [InlineData(AssignmentKind.Text, true)]
    [InlineData(AssignmentKind.MultiAction, true)]
    [InlineData(AssignmentKind.TapLock, false)]
    public void ARealKeyboardIsNotEvenOpenedForAKindNobodyAgreedTo(AssignmentKind kind, bool isNew)
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = StoredProfile.Collect(simulated.Files[Café], id => simulated.Files.GetValueOrDefault(id), isIso: true);
        var edits = new ProfileEdits(before);
        edits.SetKind(Q, kind);
        StoredProfile wanted = edits.Build();

        var real = new NotSimulated();
        SaveResult result = Saver(real).Save(new SaveApproval(Café, before.Raw, before, wanted));
        Assert.Equal((SaveOutcome.NothingWritten, isNew ? 0 : 1), (result.Outcome, real.TimesOpened));
        Assert.Equal(isNew, result.Problem!.Contains("real keyboard yet"));
        Assert.Equal(isNew, Saver(real).ProblemOf(before.Document, wanted.Document) is not null);

        Assert.Equal(SaveOutcome.Saved, Saver(simulated).Save(new SaveApproval(Café, before.Raw, before, wanted)).Outcome);
        Assert.Empty(StoredProfile.Collect(simulated.Files[Café], id => simulated.Files.GetValueOrDefault(id), isIso: true).DifferencesFrom(wanted));
        Assert.Equal(0, simulated.ReturnsWithMissingFiles);
    }

    private ProfileSaver Saver(KeyboardConnector keyboard) => new(keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } };

    private sealed class RealTransport : IHidTransport
    {
        public string DeviceName => "";

        public void Write(ReadOnlySpan<byte> request) => throw new InvalidOperationException();

        public byte[]? Read(TimeSpan timeout) => throw new InvalidOperationException();

        public void Dispose()
        {
        }
    }

    /// <summary>Stands for a USB keyboard. It can't be opened.</summary>
    private sealed class NotSimulated : KeyboardConnector
    {
        public override event EventHandler? DevicesChanged
        {
            add { }
            remove { }
        }

        public int TimesOpened { get; private set; }

        public override bool IsPresent() => true;

        internal override IHidTransport Open()
        {
            TimesOpened++;
            throw new KeyboardNotFoundException();
        }
    }
}
