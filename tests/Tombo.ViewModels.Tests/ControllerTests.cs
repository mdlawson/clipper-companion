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
        double depth = 3;
        app.Keyboard.Depth = key => key == W ? depth : 0;
        Assert.False(live.IsFollowing);
        Choose(live.Source, "The keyboard");
        await Task.Yield();
        await TickUntil(live, () => live.Depth > 2.9);
        Assert.Equal((true, "Press W on the keyboard. Esc goes back to the slider."), (live.IsFollowing, live.SourceText));
        Assert.StartsWith("3.0 mm. Pressed.", live.Status, StringComparison.Ordinal);
        Assert.Equal([1, 1], live.Presses);
        depth = 0;
        await TickUntil(live, () => live.Depth == 0);

        // Another key at once, without choosing or saving anything.
        viewer.SelectedKeys = [Q];
        app.Keyboard.Depth = key => key == Q ? 1.5 : 0;
        await TickUntil(live, () => live.Depth > 1.4);
        Assert.Equal("Press Q on the keyboard. Esc goes back to the slider.", live.SourceText);

        // Whatever needs the keyboard gets it, and then the keys are followed again.
        await app.View.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(ConnectionState.Connected, app.View.State);
        viewer.Change(edits => edits.SetName("Renamed"));
        await app.SaveAsync();
        Assert.Equal("Profile saved", app.View.Result.Title);
        app.Keyboard.Depth = key => key == Q ? 2.5 : 0;
        await TickUntil(live, () => live.Depth > 2.4);

        // A game in front ends it. So does going back to the slider.
        app.View.IsInFront = false;
        await TickUntil(live, () => live.SourceText.StartsWith("Paused", StringComparison.Ordinal));
        Assert.False(live.IsFollowing);
        app.View.IsInFront = true;
        await TickUntil(live, () => live.IsFollowing);
        Assert.True(live.Leave());
        Assert.False(live.IsFollowing);
        Assert.Empty(live.SourceText);
        await app.View.StopAsync(); // waits until the keyboard was told to stop
    });

    /// <summary>The page stops asking when it is left or the window is hidden.</summary>
    [Fact]
    public void KeysAreNoLongerFollowedWhenThePageIsGone() => AppUnderTest.Run(async app =>
    {
        LiveEditor live = Open(app, ProfileView.Live, W).Live;
        Choose(live.Source, "The keyboard");
        await Task.Yield();
        await TickUntil(live, () => live.IsFollowing && live.Depth > 0.5);
        await AppUnderTest.WaitUntil(() => !live.IsFollowing);
    });

    [Fact]
    public void FollowingGoesOnAfterAnUnplugging() => AppUnderTest.Run(async app =>
    {
        LiveEditor live = Open(app, ProfileView.Live, W).Live;
        Choose(live.Source, "The keyboard");
        await Task.Yield();
        await TickUntil(live, () => live.Depth > 0.5);
        app.Keyboard.IsConnected = false;
        await TickUntil(live, () => !live.IsFollowing && app.View.State == ConnectionState.NotConnected);
        app.Keyboard.IsConnected = true;
        await AppUnderTest.WaitUntil(() => app.View.State == ConnectionState.Connected);
        Open(app, ProfileView.Live, W);
        await TickUntil(live, () => live.IsFollowing && live.Depth > 0.5);
        await app.View.StopAsync();
    });

    /// <summary>The app was ended by force while it followed the keys. The next start finds that out.</summary>
    [Fact]
    public void ARefreshEndsWhatWasLeftOn() => AppUnderTest.Run(async app =>
    {
        int profiles = app.View.Profiles.Count;
        app.Keyboard.LeaveReadingsOn();
        await app.View.RefreshCommand.ExecuteAsync(null);
        Assert.Equal((ConnectionState.Connected, false), (app.View.State, app.View.HasConflict));
        Assert.Equal(profiles, app.View.Profiles.Count);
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
        Choose(viewer.Live.Source, "The keyboard");
        viewer.Live.Tick(Frame);
        Assert.Contains("doesn't know a way", viewer.Live.SourceText, StringComparison.Ordinal);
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

    /// <summary>As the page does while it is on show.</summary>
    private static Task TickUntil(LiveEditor live, Func<bool> isSo) => AppUnderTest.WaitUntil(() =>
    {
        live.Tick(Frame);
        return isSo();
    });

    private static void Run(LiveEditor live, int seconds)
    {
        for (TimeSpan time = TimeSpan.Zero; time < TimeSpan.FromSeconds(seconds); time += Frame)
        {
            live.Tick(Frame);
        }
    }
}
