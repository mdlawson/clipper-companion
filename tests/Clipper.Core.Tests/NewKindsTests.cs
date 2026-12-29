using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class NewKindsTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte Q = 20;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Remove a line only after the owner's yes to exactly that kind. On 29 December 2026 they agreed to the other six.</summary>
    [Fact]
    public void ARealKeyboardRefusesTheseKinds() => Assert.Equal(
        [
            "creating and deleting profiles",
        ],
        NewKinds.Refused);

    /// <summary>A real keyboard is opened for each kind of setting, which the app still calls untried. It gets no connection without a change.</summary>
    [Fact]
    public void EveryKindOfSettingIsAllowedButUntried()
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
        int opened = 0;
        foreach ((string kind, BoardSettings wantedBoard, GameMode wantedGame) in all)
        {
            SettingsPlan plan = SettingsPlan.Make(stored, wantedBoard, wantedGame);
            Assert.Equal([kind], plan.Kinds);
            Assert.Equal([kind], UntriedChanges.Find(plan));
            SettingsResult result = new SettingsSaver(real, _folder, () => []).Save(new SettingsApproval(stored, wantedBoard, wantedGame));
            Assert.Equal((SettingsOutcome.NothingWritten, ++opened), (result.Outcome, real.TimesOpened));
            Assert.NotNull(ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, wantedBoard, wantedGame)));
        }

        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, board, game)));
        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForList(new RealTransport(), new ListApproval(ProfileListChange.Delete([], 1, []))));
    }

    [Theory]
    [InlineData(AssignmentKind.Macro, true)]
    [InlineData(AssignmentKind.Text, true)]
    [InlineData(AssignmentKind.MultiAction, true)]
    [InlineData(AssignmentKind.TapLock, false)]
    public void ARealKeyboardIsOpenedForKeysTheOwnerAgreedTo(AssignmentKind kind, bool isUntried)
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = StoredProfile.Collect(simulated.Files[Café], id => simulated.Files.GetValueOrDefault(id), isIso: true);
        var edits = new ProfileEdits(before);
        edits.SetKind(Q, kind);
        StoredProfile wanted = edits.Build();

        var real = new NotSimulated();
        SaveResult result = Saver(real).Save(new SaveApproval(Café, before.Raw, before, wanted));
        Assert.Equal((SaveOutcome.NothingWritten, 1), (result.Outcome, real.TimesOpened));
        Assert.Null(Saver(real).ProblemOf(before.Document, wanted.Document));
        Assert.Equal(isUntried, UntriedChanges.Find(before, wanted).Count > 0);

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
