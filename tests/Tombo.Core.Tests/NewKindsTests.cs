using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

public sealed class NewKindsTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte Q = 20;

    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Remove a line only after somebody with a real keyboard agreed to try exactly that kind. The controller and its keys were agreed to on 2 January 2027, and the others were tried in December 2026.</summary>
    [Fact]
    public void ARealKeyboardRefusesTheseKinds() => Assert.Equal(["following how far keys are pressed"], NewKinds.Refused);

    /// <summary>One effect on all keys is an old kind. A profile that has the new kind already can still be changed in other ways.</summary>
    [Fact]
    public void EffectsOnChosenKeysAreAllowed()
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = StoredProfile.ReadAll(simulated.Files, KeyboardModel.Clipper.Iso)[0].Profile!;
        var edits = new ProfileEdits(before);
        edits.SetEffect(AnimatedEffect.All[0]);
        Assert.Empty(NewKinds.KindsOf(before.Document, edits.Document));
        edits.SetColour([Q], "#ff0000");
        Assert.Equal(["animated effects on chosen keys"], NewKinds.KindsOf(before.Document, edits.Document));
        Assert.Empty(UntriedChanges.Of(before.Document, edits.Document));
        ProfileDocument renamed = edits.Document.Copy();
        renamed.Name = "Other";
        Assert.Empty(NewKinds.KindsOf(edits.Document, renamed));

        StoredProfile wanted = edits.Build();
        var real = new NotSimulated();
        Assert.Equal(SaveOutcome.NothingWritten, Saver(real).Save(new SaveApproval(28000, before.Raw, before, wanted)).Outcome);
        Assert.Equal(1, real.TimesOpened);
        ProfileListChange create = ProfileListChange.Create(simulated.Files[15], wanted);
        var list = new ProfileListSaver(real, _folder, new UnfinishedSaves(Path.Combine(_folder, "state")), () => []);
        Assert.Equal(ListOutcome.NotChanged, list.Save(new ListApproval(create)).Outcome);
        Assert.Equal(2, real.TimesOpened);
        Assert.NotNull(ProtocolChannel.ForList(new RealTransport(), new ListApproval(create)));
        Assert.Equal(SaveOutcome.Saved, Saver(simulated).Save(new SaveApproval(28000, before.Raw, before, wanted)).Outcome);
    }

    /// <summary>A real keyboard is opened for each kind of setting. It gets no connection without a change.</summary>
    [Fact]
    public void EveryKindOfSettingIsAllowed()
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredSettings stored = StoredSettings.Read(simulated.Properties, simulated.Files, simulated.Model);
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
            SettingsResult result = new SettingsSaver(real, _folder, () => []).Save(new SettingsApproval(stored, wantedBoard, wantedGame));
            Assert.Equal((SettingsOutcome.NothingWritten, ++opened), (result.Outcome, real.TimesOpened));
            Assert.NotNull(ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, wantedBoard, wantedGame)));
        }

        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSettings(new RealTransport(), new SettingsApproval(stored, board, game)));
        Assert.NotNull(ProtocolChannel.ForList(new RealTransport(), new ListApproval(ProfileListChange.Delete([], 1, []))));
    }

    [Theory]
    [InlineData(AssignmentKind.Macro)]
    [InlineData(AssignmentKind.Text)]
    [InlineData(AssignmentKind.MultiAction)]
    [InlineData(AssignmentKind.TapLock)]
    public void ARealKeyboardIsOpenedForKeysTheOwnerAgreedTo(AssignmentKind kind)
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = StoredProfile.Collect(simulated.Files[Café], id => simulated.Files.GetValueOrDefault(id), KeyboardModel.Clipper.Iso);
        var edits = new ProfileEdits(before);
        edits.SetKind(Q, kind);
        StoredProfile wanted = edits.Build();

        var real = new NotSimulated();
        SaveResult result = Saver(real).Save(new SaveApproval(Café, before.Raw, before, wanted));
        Assert.Equal((SaveOutcome.NothingWritten, 1), (result.Outcome, real.TimesOpened));
        Assert.Null(Saver(real).ProblemOf(before.Document, wanted.Document));

        Assert.Equal(SaveOutcome.Saved, Saver(simulated).Save(new SaveApproval(Café, before.Raw, before, wanted)).Outcome);
        Assert.Empty(StoredProfile.Collect(simulated.Files[Café], id => simulated.Files.GetValueOrDefault(id), KeyboardModel.Clipper.Iso).DifferencesFrom(wanted));
        Assert.Equal(0, simulated.ReturnsWithMissingFiles);
    }

    private ProfileSaver Saver(KeyboardConnector keyboard) => new(keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } };

    private sealed class RealTransport : IHidTransport
    {
        public string DeviceName => "";

        public KeyboardModel Model => KeyboardModel.Clipper;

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
