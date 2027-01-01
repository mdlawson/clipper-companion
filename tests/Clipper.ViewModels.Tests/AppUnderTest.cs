using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Formats;
using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

/// <summary>The view models as the app sets them up, with the simulated keyboard and a folder of their own. The approvals stand for the person's yes on the page.</summary>
internal sealed class AppUnderTest : IDisposable
{
    public const string Game = @"C:\Games\Example\game.exe";

    public AppUnderTest(KeyboardModel? model = null)
    {
        Keyboard = SimulatedKeyboard.WithSampleProfiles(model: model);
        SynchronizationContext window = SynchronizationContext.Current!;
        BackupFolder = Path.Combine(Folder, "Backups");
        var saver = new ProfileSaver(Keyboard, BackupFolder, Path.Combine(Folder, "State"), () => []);
        View = new MainViewModel(
            Keyboard,
            saver,
            new SettingsSaver(Keyboard, BackupFolder, () => []),
            new ProfileListSaver(Keyboard, BackupFolder, saver.Unfinished, () => []),
            new BackupStore(BackupFolder, saver.Unfinished),
            Path.Combine(Folder, "Documents"),
            new GameRulesStore(Path.Combine(Folder, "games.json")),
            new Startup(),
            () => [Game],
            action => window.Post(_ => action(), null));
    }

    public string Folder { get; } = Directory.CreateTempSubdirectory("clipper-view-models-").FullName;

    public string BackupFolder { get; }

    public SimulatedKeyboard Keyboard { get; }

    public MainViewModel View { get; }

    /// <summary>What the list of profiles shows.</summary>
    public string Shown => string.Join("|", View.Profiles.Select(profile => profile.SpokenName));

    public static void Run(Func<AppUnderTest, Task> test, bool isConnected = true, KeyboardModel? model = null) => UiThread.Run(async () =>
    {
        using var app = new AppUnderTest(model);
        app.Keyboard.IsConnected = isConnected;
        await app.View.RefreshCommand.ExecuteAsync(null);
        await test(app);
    });

    public static async Task WaitUntil(Func<bool> isSo)
    {
        for (int i = 0; i < 1000 && !isSo(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(isSo());
    }

    public async Task SaveAsync()
    {
        PlannedSave plan = View.PlanSave()!;
        await View.SaveToKeyboardAsync(new SaveApproval(plan.ProfileId, plan.Stored, plan.Before, plan.Wanted, View.MayFreeze));
    }

    public async Task ChangeListAsync(ListChangeKind kind)
    {
        PlannedListChange plan = View.PlanListChange(kind);
        Assert.Null(plan.Problem);
        await View.SaveListAsync(new ListApproval(plan.Change!), plan.Name);
    }

    public void Dispose() => Directory.Delete(Folder, recursive: true);

    private sealed class Startup : IStartWithWindows
    {
        private bool _isOn;

        public Task<(bool IsOn, string Locked)> ReadAsync() => Task.FromResult((_isOn, ""));

        public Task<(bool IsOn, string Locked)> ChangeAsync(bool isOn) => Task.FromResult((_isOn = isOn, ""));
    }
}
