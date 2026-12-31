using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class GamesTests
{
    [Fact]
    public void AGameGetsItsProfile() => AppUnderTest.Run(async app =>
    {
        await app.View.SwitchForGameAsync(AppUnderTest.Game);
        Assert.Equal((false, "Everyday, Active|Café 日本|Games"), (app.View.IsWatchingGames, app.Shown)); // not on the list yet

        await AddAsync(app, profile: 2);
        Assert.Equal((true, "game, Games"), (app.View.IsWatchingGames, app.View.Games.Items.Single().SpokenName));
        await SwitchAsync(app);
        Assert.Equal("Everyday|Café 日本|Games, Active", app.Shown);
        Assert.Equal(BackupOutcome.None, app.View.Result.Outcome); // nothing to say when it works
    });

    [Fact]
    public void NothingSwitchesWhenTheListIsOffOrEmpty() => AppUnderTest.Run(async app =>
    {
        await AddAsync(app, profile: 2);
        app.View.Games.IsOn = false;
        await SwitchAsync(app);
        Assert.Equal((false, "Everyday, Active|Café 日本|Games"), (app.View.IsWatchingGames, app.Shown));

        app.View.Games.IsOn = true;
        Assert.True(app.View.IsWatchingGames);
        app.View.Games.Selected = app.View.Games.Items.Single();
        await app.View.Games.RemoveAsync();
        await SwitchAsync(app);
        Assert.Equal((false, "Everyday, Active|Café 日本|Games"), (app.View.IsWatchingGames, app.Shown));
    });

    [Fact]
    public void NothingSwitchesWhileTheKeyboardMayFreeze() => AppUnderTest.Run(async app =>
    {
        await AddAsync(app, profile: 2);
        app.Keyboard.UseSixLayers();
        await app.View.RefreshCommand.ExecuteAsync(null);
        await SwitchAsync(app);
        Assert.Equal("Everyday, Active|Café 日本|Games", app.Shown);
        await app.View.LoadGamesAsync();
        Assert.Contains("lighting layers", app.View.Games.Paused);
    });

    /// <summary>The number of a deleted profile can be given to a new one.</summary>
    [Fact]
    public void DeletingAProfileRemovesItsGames() => AppUnderTest.Run(async app =>
    {
        await AddAsync(app, profile: 2);
        app.View.SelectedIndex = 2;
        await app.ChangeListAsync(ListChangeKind.Delete);
        Assert.False(app.View.IsWatchingGames);
        Assert.Empty(app.View.Games.Items);
    });

    private static async Task AddAsync(AppUnderTest app, int profile)
    {
        await app.View.LoadGamesAsync();
        app.View.Games.Program = app.View.Games.Programs.Single();
        app.View.Games.Profile = app.View.Games.Profiles[profile];
        await app.View.Games.AddGameAsync();
        Assert.Equal("", app.View.Games.Problem);
    }

    /// <summary>The app looks twice a second.</summary>
    private static async Task SwitchAsync(AppUnderTest app)
    {
        for (int i = 0; i < 4; i++)
        {
            await app.View.SwitchForGameAsync(AppUnderTest.Game);
            await Task.Delay(100);
        }
    }
}
