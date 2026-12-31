using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class FilesTests
{
    [Theory]
    [InlineData("work.json", "Profile file saved")]
    [InlineData("work.cprofile", "Corsair profile file saved")]
    public void AProfileGoesToAFileAndBack(string name, string message) => AppUnderTest.Run(async app =>
    {
        string path = Path.Combine(app.Folder, name);
        app.View.Viewer.Change(edits => edits.SetName("Work"));
        await app.View.Files.SaveProfileAsync(path);
        Assert.Equal((BackupOutcome.Saved, message, ""), (app.View.Result.Outcome, app.View.Result.Title, app.View.Files.Error));
        Assert.False(app.View.HasUnsavedChanges); // a file is enough to close the app without a question

        app.View.SelectedIndex = 1;
        await app.View.Files.OpenProfileAsync(path);
        Assert.Equal("", app.View.Files.Error);
        Assert.Equal("Work, Edited", app.View.Profiles[1].SpokenName);
        Assert.False(Directory.Exists(app.BackupFolder)); // nothing went to the keyboard
    });

    [Fact]
    public void SettingsGoToAFileAndBack() => AppUnderTest.Run(async app =>
    {
        string path = Path.Combine(app.Folder, "settings.json");
        double before = app.View.Settings.Brightness, wanted = before == 50 ? 60 : 50;
        app.View.Settings.Brightness = wanted;
        await app.View.Files.SaveSettingsAsync(path, isGameMode: false);
        app.View.Settings.Brightness = before;
        await app.View.Files.OpenSettingsAsync(path);
        Assert.Equal((wanted, ""), (app.View.Settings.Brightness, app.View.Files.Error));
    });

    [Fact]
    public void AFileThatCannotBeUsedChangesNothing() => AppUnderTest.Run(async app =>
    {
        string path = Path.Combine(app.Folder, "other.json");
        File.WriteAllText(path, "{ \"format\": \"something else\" }");
        await app.View.Files.OpenProfileAsync(path);
        Assert.NotEqual("", app.View.Files.Error);
        app.View.Files.CloseErrorCommand.Execute(null);
        Assert.Equal("", app.View.Files.Error);

        await app.View.Files.OpenSettingsAsync(Path.Combine(app.Folder, "missing.json"));
        Assert.NotEqual("", app.View.Files.Error);
        Assert.False(app.View.HasUnsavedChanges);
    });
}
