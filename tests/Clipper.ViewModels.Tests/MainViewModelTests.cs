using Clipper.Core;
using Clipper.Formats;
using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class MainViewModelTests
{
    [Fact]
    public void ShowsWhatTheKeyboardHas() => AppUnderTest.Run(app =>
    {
        Assert.Equal((ConnectionState.Connected, "Connected", KeyboardModel.Clipper.Firmware), (app.View.State, app.View.StatusTitle, app.View.FirmwareVersion));
        Assert.Equal("Everyday, Active|Café 日本|Games", app.Shown);
        Assert.Equal((0, "", false), (app.View.SelectedIndex, app.View.SaveNote, app.View.CanSaveToKeyboard));
        return Task.CompletedTask;
    });

    [Fact]
    public void SaysWhenThereIsNoKeyboard() => AppUnderTest.Run(app =>
    {
        Assert.Equal((ConnectionState.NotConnected, "Not connected", ""), (app.View.State, app.View.StatusTitle, app.Shown));
        Assert.False(app.View.BackUpCommand.CanExecute(null));
        Assert.Null(app.View.PlanSave());
        Assert.NotNull(app.View.PlanListChange(ListChangeKind.New).Problem);
        return Task.CompletedTask;
    }, isConnected: false);

    [Fact]
    public void AChangeIsMarkedAndSaved() => AppUnderTest.Run(async app =>
    {
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        Assert.Equal("Work, Active, Edited|Café 日本|Games", app.Shown);
        Assert.Equal((true, true, "1 change not saved."), (app.View.CanSaveToKeyboard, app.View.HasUnsavedChanges, app.View.SaveNote));

        await app.SaveAsync();
        Assert.Equal((BackupOutcome.Saved, "Profile saved"), (app.View.Result.Outcome, app.View.Result.Title));
        Assert.Equal("Work, Active|Café 日本|Games", app.Shown);
        Assert.Equal((false, false, false), (app.View.CanSaveToKeyboard, app.View.HasUnsavedChanges, app.View.IsSaving));
        Assert.Single(Directory.GetFiles(app.BackupFolder));

        app.View.Result.CloseCommand.Execute(null);
        Assert.Equal(BackupOutcome.None, app.View.Result.Outcome);
    });

    /// <summary>The yes was for the profile that was on show then.</summary>
    [Fact]
    public void AnApprovalForAnotherProfileIsRefused() => AppUnderTest.Run(async app =>
    {
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        PlannedSave plan = app.View.PlanSave()!;
        app.View.SelectedIndex = 1;
        await app.View.SaveToKeyboardAsync(new SaveApproval(plan.ProfileId, plan.Stored, plan.Before, plan.Wanted));
        Assert.Equal((BackupOutcome.Failed, "Not saved"), (app.View.Result.Outcome, app.View.Result.Title));
        Assert.False(Directory.Exists(app.BackupFolder));

        await app.View.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Work, Active, Edited|Café 日本|Games", app.Shown);
    });

    [Fact]
    public void ChangesOutliveUnplugging() => AppUnderTest.Run(async app =>
    {
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        app.Keyboard.IsConnected = false;
        await AppUnderTest.WaitUntil(() => app.View.State == ConnectionState.NotConnected);
        Assert.Equal(("", true), (app.Shown, app.View.HasUnsavedChanges));

        app.Keyboard.IsConnected = true;
        await AppUnderTest.WaitUntil(() => app.View.State == ConnectionState.Connected);
        Assert.Equal("Work, Active, Edited|Café 日本|Games", app.Shown);
        Assert.True(app.View.CanSaveToKeyboard);
    });

    [Fact]
    public void AfterAFreezeItAsksToUnplugAndKeepsTheChanges() => AppUnderTest.Run(async app =>
    {
        app.Keyboard.FreezeDuringNextSave();
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        await app.SaveAsync();
        Assert.Equal((ConnectionState.Failed, "The keyboard is stuck", BackupOutcome.Failed), (app.View.State, app.View.StatusTitle, app.View.Result.Outcome));
        Assert.Contains("plug it in again", app.View.Result.Detail);
        Assert.True(app.View.HasUnsavedChanges);

        await app.View.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(BackupOutcome.None, app.View.Result.Outcome); // an answer means that it was unplugged
        Assert.Contains("Save cut off", app.View.Profiles[0].Note);
        Assert.NotEqual("", app.View.UnfinishedText);

        await app.SaveAsync();
        Assert.Equal((BackupOutcome.Saved, "", "Work, Active|Café 日本|Games"), (app.View.Result.Outcome, app.View.UnfinishedText, app.Shown));
    });

    [Fact]
    public void SaysWhenAProfileHasTooManyLayers() => AppUnderTest.Run(async app =>
    {
        app.Keyboard.UseSixLayers();
        await app.View.RefreshCommand.ExecuteAsync(null);
        Assert.Equal((true, "This profile has 6 lighting layers"), (app.View.MayFreeze, app.View.LayerNoteTitle));
        Assert.False(app.View.CanSaveToKeyboard);

        app.View.SelectedIndex = 1;
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        Assert.Equal(("", false), (app.View.LayerNote, app.View.CanSaveToKeyboard)); // the one in use would be loaded again
        Assert.StartsWith("1 change not saved. ", app.View.SaveNote);
    });

    [Fact]
    public void ABackupIsShownInsteadOfTheKeyboard() => AppUnderTest.Run(async app =>
    {
        await app.View.BackUpCommand.ExecuteAsync(null);
        Assert.Equal((BackupOutcome.Saved, "Backup saved"), (app.View.Result.Outcome, app.View.Result.Title));

        await app.View.OpenBackupAsync(Assert.Single(Directory.GetFiles(app.BackupFolder)));
        Assert.Equal((true, "Profiles in a backup"), (app.View.IsBackupOpen, app.View.SourceTitle));
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        Assert.Equal((false, true), (app.View.CanSaveToKeyboard, app.View.HasUnsavedBackupChanges));
        Assert.Contains("from a backup", app.View.SaveNote);

        app.View.CloseBackupCommand.Execute(null);
        Assert.Equal((false, "Everyday, Active|Café 日本|Games"), (app.View.IsBackupOpen, app.Shown));

        string damaged = Path.Combine(app.Folder, "damaged.json");
        File.WriteAllText(damaged, "{}");
        await app.View.OpenBackupAsync(damaged);
        Assert.NotEqual("", app.View.OpenError);
        Assert.False(app.View.IsBackupOpen);
    });

    [Fact]
    public void SettingsAreSaved() => AppUnderTest.Run(async app =>
    {
        double wanted = app.View.Settings.Brightness == 50 ? 60 : 50;
        app.View.Settings.Brightness = wanted;
        Assert.Equal((true, "1 change not saved."), (app.View.CanSaveSettings, app.View.SettingsNote));

        await app.View.SaveSettingsAsync(new SettingsApproval(app.View.Settings.Edits!.Original, app.View.Settings.Edits.Board, app.View.Settings.Edits.Game));
        Assert.Equal((BackupOutcome.Saved, "Settings saved"), (app.View.Result.Outcome, app.View.Result.Title));
        Assert.Equal((wanted, false, ""), (app.View.Settings.Brightness, app.View.CanSaveSettings, app.View.SettingsNote));
    });

    [Fact]
    public void FollowsTheKeysOfTheKeyboard() => AppUnderTest.Run(async app =>
    {
        app.Keyboard.SwitchProfile(2);
        await app.View.FollowActiveProfileAsync();
        Assert.Equal("Everyday|Café 日本|Games, Active", app.Shown);
    });
}
