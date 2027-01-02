using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Tombo.Core.Simulation;
using Tombo.Core;
using Tombo.Hid;
using Tombo.ViewModels;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace Tombo;

public partial class App : Application
{
    private MainWindow? _window;
    private QuitSignal? _quitSignal;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        SimulationOptions? simulation = SimulationOptions.Parse(Environment.GetCommandLineArgs());

        // The app lives in the tray, so starting it again shows the copy that is already running.
        AppInstance instance = AppInstance.FindOrRegisterForKey(simulation is null ? "main" : "simulated");
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Environment.Exit(0);
        }

        // The simulated path never creates a UsbKeyboard, so UI tests cannot reach a real one.
        SimulatedKeyboard? simulated = simulation?.CreateKeyboard();
        KeyboardConnector keyboard = simulated is null ? new UsbKeyboard() : simulated;
        string local = ApplicationData.Current.LocalFolder.Path;
        string backupFolder = simulation?.BackupFolder ?? Path.Combine(local, "Backups"); // Windows keeps this folder until the app is uninstalled
        ProfileSaver saver = simulation is null
            ? new ProfileSaver(keyboard, backupFolder, Path.Combine(local, "UnfinishedSaves"), OtherPrograms.Find, Path.Combine(local, "SaveLogs"))
            : new ProfileSaver(keyboard, backupFolder, simulation.StateFolder, () => []);

        var settingsSaver = new SettingsSaver(keyboard, backupFolder, simulation is null ? OtherPrograms.Find : () => []);

        var listSaver = new ProfileListSaver(keyboard, backupFolder, saver.Unfinished, simulation is null ? OtherPrograms.Find : () => []);

        DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
        var store = new BackupStore(backupFolder, saver.Unfinished);
        string oldBackupFolder = simulation?.OldBackupFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var viewModel = new MainViewModel(keyboard, saver, settingsSaver, listSaver, store, oldBackupFolder,
            new GameRulesStore(Path.Combine(simulation?.StateFolder ?? local, "games.json")), new StartWithWindows(isPretended: simulation is not null), ProgramInFront.Running, action => dispatcher.TryEnqueue(() => action()),
            simulated is null ? new GamepadReader() : new SimulatedController(simulated));
        _window = new MainWindow(viewModel);
        if (simulation is not null && _window.Content is FrameworkElement content)
        {
            content.RequestedTheme = simulation.Theme;
            _window.AppWindow.TitleBar.PreferredTheme = simulation.Theme switch
            {
                ElementTheme.Light => TitleBarTheme.Light,
                ElementTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }

        instance.Activated += (_, e) =>
        {
            string? file = SuggestedFile.Of((e.Data as ILaunchActivatedEventArgs)?.Arguments);
            dispatcher.TryEnqueue(() =>
            {
                if (file is null)
                {
                    _window.ShowFromTray();
                }
                else
                {
                    _window.Suggest(file);
                }
            });
        };
        _quitSignal = new QuitSignal(simulation is not null, () => dispatcher.TryEnqueue(_window.QuitIfIdle));
        if (simulation?.IsInTray ?? AppInstance.GetCurrent().GetActivatedEventArgs()?.Kind == ExtendedActivationKind.StartupTask)
        {
            _window.StartInTray();
        }
        else
        {
            _window.Activate();
        }

        await viewModel.RefreshCommand.ExecuteAsync(null);
        if (SuggestedFile.Of(Environment.GetCommandLineArgs()) is { } suggested)
        {
            _window.Suggest(suggested);
        }
    }
}
