using Clipper.Core;
using Clipper.Formats;
using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class SuggestionTests
{
    private const string Settings = "\"pressDistance\": { \"default\": 2.0, \"keys\": { \"W\": 1.2 } }, \"macros\": { \"G\": { \"text\": \"gg\" } }";

    [Fact]
    public void ANewProfileIsCreatedAndGetsItsPrograms() => AppUnderTest.Run(async app =>
    {
        SuggestionViewModel suggestion = (await app.View.ReadSuggestionAsync(Save(app, "Shooter")))!;
        Assert.Equal(("A new profile", true, false), (suggestion.Target!.Name, suggestion.CanGoOn, suggestion.ReplacesEdits));
        Assert.Contains(suggestion.Changes, change => change.Value == "1.2 mm: W");
        Assert.Equal("“gg”", Assert.Single(suggestion.Typed).Value);
        Assert.Equal(("Why", "https://example.com/a"), (suggestion.Note, suggestion.Sources));
        Assert.Equal("Everyday, Active|Café 日本|Games", app.Shown); // only looked at

        PlannedListChange plan = app.View.PlanSuggestedProfile(suggestion);
        Assert.Null(plan.Problem);
        ushort created = (await app.View.SaveListAsync(new ListApproval(plan.Change!), plan.Name))!.Value;
        Assert.False(app.View.IsWatchingGames);
        await app.View.Games.AddSuggestedAsync(suggestion.ChosenPrograms, created);

        Assert.Equal("Everyday, Active|Café 日本|Games|Shooter", app.Shown);
        ProfileDocument stored = app.View.Viewer.Edits!.Original.Document;
        Assert.Equal((1.2, 2.0, "gg"), (stored.Press!.Of("W"), stored.Press.Of("A"), stored.Macros!["G"].Text));
        await app.View.LoadGamesAsync();
        Assert.Equal("game, Shooter", app.View.Games.Items.Single().SpokenName);
    });

    [Fact]
    public void AProfileThatIsThereIsOnlyChangedInTheEditor() => AppUnderTest.Run(async app =>
    {
        app.View.SelectedIndex = 1;
        app.View.Viewer.Change(edits => edits.SetPress([26], 3.0));
        SuggestionViewModel suggestion = (await app.View.ReadSuggestionAsync(Save(app, "café 日本")))!;
        Assert.Equal(("Café 日本", true), (suggestion.Target!.Name, suggestion.ReplacesEdits));
        app.View.SelectedIndex = 0;
        await app.View.EditSuggestionAsync(suggestion);

        Assert.Equal((1, "", 1.2), (app.View.SelectedIndex, app.View.Viewer.EditProblem, app.View.Viewer.Edits!.Document.Press!.Of("W")));
        Assert.True(app.View.HasUnsavedChanges);
        Assert.False(Directory.Exists(app.BackupFolder)); // nothing went to the keyboard
        Assert.True(app.View.IsWatchingGames);
        app.View.Viewer.UndoCommand.Execute(null);
        Assert.Equal(3.0, app.View.Viewer.Edits.Document.Press!.Of("W")); // what was there before comes back
    });

    [Fact]
    public void AProgramThatWasLeftOutIsNotAdded() => AppUnderTest.Run(async app =>
    {
        SuggestionViewModel suggestion = (await app.View.ReadSuggestionAsync(Save(app, "Café 日本")))!;
        suggestion.Programs.Single().IsChosen = false;
        await app.View.EditSuggestionAsync(suggestion);
        Assert.False(app.View.IsWatchingGames);
    });

    [Fact]
    public void ASuggestionThatDoesNotFitChangesNothing() => AppUnderTest.Run(async app =>
    {
        // "Everyday" has key actions that the app doesn't know, so it can't get others.
        SuggestionViewModel suggestion = (await app.View.ReadSuggestionAsync(Save(app, "Everyday")))!;
        Assert.False(suggestion.CanGoOn);
        Assert.Contains("does not know", suggestion.Problem);
        await app.View.EditSuggestionAsync(suggestion);
        Assert.Equal((false, false), (app.View.HasUnsavedChanges, app.View.IsWatchingGames));
        suggestion.Target = suggestion.Targets[0];
        Assert.True(suggestion.CanGoOn);

        Assert.Null(await app.View.ReadSuggestionAsync(Path.Combine(app.Folder, "missing.json")));
        Assert.NotEqual("", app.View.Files.Error);
    });

    [Fact]
    public void WithoutAKeyboardItIsExplained() => AppUnderTest.Run(
        async app =>
        {
            Assert.Null(await app.View.ReadSuggestionAsync(Save(app, "Shooter")));
            Assert.Contains("Connect the keyboard", app.View.Files.Error);
        },
        isConnected: false);

    private static string Save(AppUnderTest app, string name)
    {
        string path = Path.Combine(app.Folder, "suggestion.json");
        File.WriteAllText(path, $$"""
            { "format": "clipper-profile", "version": 2, "name": "{{name}}", "note": "Why", "sources": ["https://example.com/a"], "programs": ["{{AppUnderTest.Game.Replace(@"\", @"\\")}}"], {{Settings}} }
            """);
        return path;
    }
}
