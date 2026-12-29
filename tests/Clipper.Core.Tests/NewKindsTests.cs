using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class NewKindsTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte Q = 20;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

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
