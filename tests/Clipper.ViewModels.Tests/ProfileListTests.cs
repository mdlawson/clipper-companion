using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class ProfileListTests
{
    [Fact]
    public void ProfilesAreMovedCopiedUsedAndDeleted() => AppUnderTest.Run(async app =>
    {
        await app.ChangeListAsync(ListChangeKind.MoveDown);
        Assert.Equal("Café 日本|Everyday, Active|Games", app.Shown);
        Assert.Equal("Profile moved", app.View.Result.Title);
        Assert.Equal(1, app.View.SelectedIndex); // it stays selected

        await app.ChangeListAsync(ListChangeKind.Copy);
        Assert.Equal(4, app.View.Profiles.Count);
        Assert.Equal(("Profile created", 3), (app.View.Result.Title, app.View.SelectedIndex));

        app.View.SelectedIndex = 0;
        await app.ChangeListAsync(ListChangeKind.Use);
        Assert.StartsWith("Café 日本, Active|Everyday|Games|", app.Shown);
        Assert.Equal("Profile switched", app.View.Result.Title);

        app.View.SelectedIndex = 3;
        await app.ChangeListAsync(ListChangeKind.Delete);
        Assert.Equal("Café 日本, Active|Everyday|Games", app.Shown);
        Assert.Equal(("Profile deleted", 2), (app.View.Result.Title, app.View.SelectedIndex));
    });

    [Fact]
    public void WhatIsNotPossibleIsRefusedWithAReason() => AppUnderTest.Run(async app =>
    {
        Assert.Equal("There is no other place for this profile.", app.View.PlanListChange(ListChangeKind.MoveUp).Problem);
        Assert.NotNull(app.View.PlanListChange(ListChangeKind.Delete).Problem); // it is in use
        app.View.SelectedIndex = 2;
        Assert.Equal("There is no other place for this profile.", app.View.PlanListChange(ListChangeKind.MoveDown).Problem);
        Assert.Null(app.View.PlanListChange(ListChangeKind.MoveUp).Problem);
        Assert.Equal("This profile can't be read, so nothing can be made from it. Choose another one.", app.View.PlanListChange(ListChangeKind.Copy).Problem); // the third sample is damaged

        app.View.SelectedIndex = 1; // the first has key actions that the app does not know
        await app.ChangeListAsync(ListChangeKind.New);
        await app.ChangeListAsync(ListChangeKind.New);
        Assert.StartsWith("The keyboard has room for 5 profiles", app.View.PlanListChange(ListChangeKind.New).Problem);

        await app.View.BackUpCommand.ExecuteAsync(null);
        await app.View.OpenBackupAsync(Directory.GetFiles(app.BackupFolder).Order().Last());
        Assert.Equal("Only profiles on the keyboard can be used or moved.", app.View.PlanListChange(ListChangeKind.Use).Problem);
        Assert.Equal("Only profiles on the keyboard can be deleted.", app.View.PlanListChange(ListChangeKind.Delete).Problem);
    });

    [Fact]
    public void ACopyLeavesOutUnsavedChangesAndSaysSo() => AppUnderTest.Run(app =>
    {
        Assert.Equal("The same as “Everyday”", app.View.PlanListChange(ListChangeKind.Copy).Details[1].Value);
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        PlannedListChange plan = app.View.PlanListChange(ListChangeKind.Copy);
        Assert.Equal("The same as “Everyday”, without the changes that aren't saved", plan.Details[1].Value);
        Assert.DoesNotContain("Work", plan.Name);
        return Task.CompletedTask;
    });
}
