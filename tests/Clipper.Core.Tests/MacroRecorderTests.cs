using Clipper.Formats;

namespace Clipper.Core.Tests;

public class MacroRecorderTests
{
    private const int ScanA = 0x1e, ScanC = 0x2e, ScanCtrl = 0x1d, ScanHash = 0x2b;

    private readonly MacroRecorder _recorder = new();

    [Fact]
    public void KeysAndWaitsBecomeSteps()
    {
        Assert.True(Add(ScanCtrl, true, 1000));
        Assert.True(Add(ScanC, true, 1080));
        Assert.False(Add(ScanC, true, 1500)); // repeating
        Assert.True(Add(ScanC, false, 1530));
        Assert.True(Add(ScanCtrl, false, 1530));
        Assert.Equal(["L Ctrl down", "80 ms", "C down", "450 ms", "C up", "L Ctrl up"], _recorder.Steps);
    }

    [Fact]
    public void KeysStillDownAreReleasedAtTheEnd()
    {
        Assert.False(Add(ScanA, false, 0)); // was down before the recording
        Assert.False(Add(0x7f, true, 0));
        Assert.Empty(_recorder.Steps);
        Add(ScanCtrl, true, 0);
        Add(ScanA, true, 100_000);
        Assert.Equal(["L Ctrl down", "60000 ms", "A down", "L Ctrl up", "A up"], _recorder.Steps);
    }

    [Fact]
    public void TheKeyNextToEnterDependsOnTheLayout()
    {
        _recorder.Add(ScanHash, false, true, isIso: true, TimeSpan.Zero);
        _recorder.Add(ScanHash, false, false, isIso: true, TimeSpan.Zero);
        _recorder.Add(ScanHash, false, true, isIso: false, TimeSpan.Zero);
        Assert.Equal(["# down", "# up", "US \\ down", "US \\ up"], _recorder.Steps);
    }

    [Fact]
    public void ALongRecordingIsStillAMacroTheKeyboardCanKeep()
    {
        int time = 0;
        Add(ScanCtrl, true, time++);
        for (int i = 0; i < 300; i++)
        {
            Add(ScanA, true, time++);
            Add(ScanA, false, time++);
        }

        Assert.True(_recorder.IsFull);
        Assert.False(Add(ScanC, true, time++));
        Assert.True(Add(ScanCtrl, false, time));
        Assert.InRange(_recorder.Steps.Count, 390, 400);
        ProfileEdits edits = ProfileEditsTests.Edits(28100);
        edits.SetKind(20, AssignmentKind.Macro);
        edits.SetMacro(20, _recorder.Steps, false);
    }

    [Fact]
    public void EveryKeyAMacroCanSendCanBeRecorded()
    {
        var names = new HashSet<string>();
        for (int code = 0; code < 0x80; code++)
        {
            foreach ((bool isExtended, bool isIso) in ((bool, bool)[])[(false, true), (false, false), (true, true)])
            {
                var recorder = new MacroRecorder();
                if (recorder.Add(code, isExtended, true, isIso, TimeSpan.Zero))
                {
                    names.Add(recorder.Steps[0][..^" down".Length]);
                }
            }
        }

        string[] sent = [.. Keys.SendNames.Where(name => Keys.SendNames.ToList().IndexOf(name) < Keys.SendNames.ToList().IndexOf("Left click"))];
        Assert.Empty(sent.Except(names));
        Assert.Empty(names.Except(sent));
    }

    private bool Add(int scanCode, bool isDown, int milliseconds) => _recorder.Add(scanCode, false, isDown, isIso: true, TimeSpan.FromMilliseconds(milliseconds));
}
