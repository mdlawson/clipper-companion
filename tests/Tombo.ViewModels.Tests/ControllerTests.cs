using Tombo.Core;
using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.ViewModels.Tests;

public class ControllerTests
{
    private const byte A = 4, D = 7, Q = 20, W = 26;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33);

    [Fact]
    public void KeysGoOnTheControllerAndTheSticksAreTuned() => AppUnderTest.Run(async app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Controller, Q, W);
        ControllerEditor editor = viewer.Controller;
        Choose(editor.Target, "Left stick up");
        await Task.Yield();
        Assert.Equal("Left stick up", editor.Target.Items[editor.Target.SelectedIndex]);
        Assert.Equal("Left stick up", viewer.PlacedKeys.Single(key => key.Code == Q).Picture.Caption);

        editor.ToggleSquare();
        editor.ToggleDiagonal();
        editor.Diagonal = 30;
        Choose(editor.Part, "Right trigger");
        await Task.Yield();
        Assert.False(editor.IsStick);
        Choose(editor.Curve, "S-shaped");
        Choose(editor.Curve, "Custom");
        Assert.Equal(6, editor.Points.Count); // it starts from the curve that was there
        editor.AddPoint();
        Assert.Equal("Starts at 2.0 mm", editor.Points[0].Where);
        Assert.Equal("At the bottom", editor.Points[^1].Where);
        Assert.Contains("50 % is about 3.6 mm down", editor.DepthText); // docs/firmware.md
        Assert.Equal((30, 28), (editor.Points[2].Depth, editor.Points[2].Output));
        Assert.Equal((45, 33), (editor.Points[3].Depth, editor.Points[3].Output));
        editor.Points[3].Output = 90;
        editor.Points[3].Depth = 20; // before the one in front of it
        Assert.Contains("go up", viewer.EditProblem, StringComparison.Ordinal);
        await Task.Yield();
        Assert.Equal((45, 90), (editor.Points[3].Depth, editor.Points[3].Output));
        editor.Points[1].Remove();
        ControllerSettings settings = viewer.Edits!.Document.Controller!;
        Assert.Equal(new StickSettings(ControllerCurve.Linear, IsSquare: true, Diagonal: 30), settings.LeftStick);
        Assert.Equal([(0, 0), (30, 28), (45, 90), (60, 38), (80, 65), (100, 100)], settings.RightTrigger.Points!);

        await app.SaveAsync();
        Assert.Equal("Profile saved", app.View.Result.Title);
        Assert.Equal(settings, viewer.Edits!.Document.Controller);
        Assert.Contains("not a controller now", editor.ModeText, StringComparison.Ordinal);
    });

    [Fact]
    public void TurningTheControllerOnKeepsTheOtherKeysTyping() => AppUnderTest.Run(async app =>
    {
        SettingsViewModel settings = app.View.Settings;
        Assert.Equal((true, false), (settings.HasController, settings.IsControllerOn));
        Choose(settings.ControllerType, "Xbox controller");
        await Task.Yield();
        Assert.Equal((true, true, false), (settings.IsControllerOn, settings.OtherKeysType, settings.ControllerKeysType));
        Assert.Equal("Controller", Assert.Single(settings.Edits!.Changes()).Name);
        await app.View.SaveSettingsAsync(new SettingsApproval(settings.Edits.Original, settings.Edits.Board, settings.Edits.Game));
        Assert.Equal("Settings saved", app.View.Result.Title);
        Assert.Equal(new ControllerMode("xbox", false, true), settings.Edits!.Original.Board!.Controller); // read from the keyboard again
        Assert.Contains("is a controller now", app.View.Viewer.Controller.ModeText, StringComparison.Ordinal);
    });

    [Fact]
    public void OtherSettingsAreTriedWithoutChangingAnything() => AppUnderTest.Run(async app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Live, W);
        LiveEditor live = viewer.Live;
        viewer.Change(edits => edits.SetKeyPress([W], 2.0, null));
        live.StartAgain();
        await Task.Yield();
        Assert.Equal(["Now", "Trying"], live.Lanes);
        Assert.Equal((2.0, false), (live.Press, live.IsRapidTriggerOn));
        live.Press = 1.0;
        live.ToggleRapidTrigger();
        await Task.Yield();
        live.RapidPress = 0.3;
        live.RapidRelease = 0.3;
        await Task.Yield();
        int changes = viewer.Changes.Count;
        live.Depth = 1.5;
        live.Tick(Frame);
        Assert.Equal([false, true], live.Samples[^1].Sent);
        live.Depth = 3;
        live.Depth = 2.5; // up by more than 0.3 mm
        live.Tick(Frame);
        Assert.Equal([true, false], live.Samples[^1].Sent);
        Assert.Equal("2.5 mm. Not pressed. It is pressed at 2.8 mm.", live.Status);
        live.Depth = 3;
        Assert.Equal([1, 2], live.Presses);
        Assert.Equal(changes, viewer.Changes.Count);

        live.Use();
        Assert.Equal((1.0, new RapidTriggerSettings(0.3, 0.3, false)), (viewer.Edits!.Document.Press!.Of("W"), viewer.Edits.Document.RapidTrigger!["W"]));
        Assert.False(live.CanUse);
        viewer.UndoCommand.Execute(null); // it was one change
        Assert.Equal((2.0, false), (viewer.Edits.Document.Press!.Of("W"), viewer.Edits.Document.RapidTrigger!.TryGet("W", out _)));
    });

    [Fact]
    public void ExamplesMoveTheKeyByThemselves() => AppUnderTest.Run(async app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Live, W);
        LiveEditor live = viewer.Live;
        live.Press = 1;
        live.ToggleRapidTrigger();
        await Task.Yield();
        foreach (string example in live.Source.Items.Skip(1).SkipLast(1))
        {
            Choose(live.Source, example);
            await Task.Yield();
            Run(live, 4);
            Assert.True(live.Presses.All(count => count > 0), example);
            Assert.InRange(live.Samples.Max(sample => sample.First), 3, 4);
            Assert.InRange(live.Samples.Count, 100, LiveEditor.SamplesShown);
        }
    });

    [Fact]
    public void BothKeysOfAPairAreShown() => AppUnderTest.Run(async app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Live, A);
        LiveEditor live = viewer.Live;
        Assert.Equal(["Now: A", "Now: D", "Trying: A", "Trying: D"], live.Lanes);
        Choose(live.PairMode, "Neither is sent");
        live.Press = 1;
        await Task.Yield();
        live.Depth = 3;
        live.SecondDepth = 3;
        live.Tick(Frame);
        Assert.Equal([false, true, false, false], live.Samples[^1].Sent); // the last key wins now
        live.Use();
        Assert.Equal("neutral", viewer.Edits!.Document.FlashTap!.Mode);
        Assert.NotEqual(1, viewer.Edits.Document.Press!.Of("D")); // only the selected key
    });

    [Fact]
    public void TheKeyboardItselfCanMoveTheKey() => AppUnderTest.Run(async app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Live, W);
        LiveEditor live = viewer.Live;
        TimeSpan now = TimeSpan.Zero;
        live.Reader = new SimulatedController(app.Keyboard, () => now);
        Choose(live.Source, "The keyboard");
        await Task.Yield();
        Assert.True(live.CanPrepare);
        live.Prepare();
        Assert.True(live.CanPrepare); // nothing is saved yet
        await app.SaveAsync();
        Assert.Equal("Profile saved", app.View.Result.Title);
        Assert.Contains("Turn the Xbox controller on", live.SourceText, StringComparison.Ordinal);
        Run(live, 1);
        Assert.Equal(0, live.Depth);

        Choose(app.View.Settings.ControllerType, "Xbox controller");
        SettingsEdits edits = app.View.Settings.Edits!;
        await app.View.SaveSettingsAsync(new SettingsApproval(edits.Original, edits.Board, edits.Game));
        Assert.Contains("comes from the keyboard", live.SourceText, StringComparison.Ordinal);
        now = TimeSpan.FromSeconds(0.75); // the deepest point of the made-up presses
        live.Tick(Frame);
        Assert.InRange(live.Depth, 3.7, 3.9);
    });

    [Fact]
    public void AModelWithoutAControllerSaysSo() => AppUnderTest.Run(app =>
    {
        ProfileViewModel viewer = Open(app, ProfileView.Controller, W);
        Assert.Equal((false, false), (viewer.HasController, app.View.Settings.HasController));
        Assert.Contains("does not know how", viewer.Controller.Help, StringComparison.Ordinal);
        Assert.Empty(viewer.Controller.ModeText);
        viewer.View = ProfileView.Live;
        Assert.True(viewer.Live.CanTry);
        return Task.CompletedTask;
    }, model: KeyboardModel.VanguardPro96);

    private static ProfileViewModel Open(AppUnderTest app, ProfileView view, params byte[] keys)
    {
        app.View.SelectedIndex = 1;
        ProfileViewModel viewer = app.View.Viewer;
        (viewer.View, viewer.SelectedKeys) = (view, keys);
        return viewer;
    }

    private static void Choose(Choice choice, string name) => choice.SelectedIndex = Assert.Single(choice.Items.Index(), item => item.Item == name).Index;

    private static void Run(LiveEditor live, int seconds)
    {
        for (TimeSpan time = TimeSpan.Zero; time < TimeSpan.FromSeconds(seconds); time += Frame)
        {
            live.Tick(Frame);
        }
    }
}
