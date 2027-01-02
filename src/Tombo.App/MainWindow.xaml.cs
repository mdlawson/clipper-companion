using System.ComponentModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI;
using Tombo.ViewModels;
using Windows.Graphics;

namespace Tombo;

/// <summary>The window and its tray icon. Closing the window hides it; Quit in the tray menu ends the app.</summary>
public sealed partial class MainWindow : Window
{
    private const int WidthInDips = 1260;
    private const int HeightInDips = 860;
    private const int MinimumWidthInDips = 900;
    private const int MinimumHeightInDips = 640;

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1.5);

    private static readonly TimeSpan BetweenLooksAtFront = TimeSpan.FromSeconds(0.5);

    private readonly MainPage _page;
    private readonly ProgramInFront _front = new();
    private readonly DispatcherQueueTimer _watch;
    private readonly DispatcherTimer _follow = new() { Interval = BetweenLooks };

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        double scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        RectInt32 screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Resize(new SizeInt32(Math.Min((int)(WidthInDips * scale), screen.Width), Math.Min((int)(HeightInDips * scale), screen.Height)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(MinimumWidthInDips * scale), screen.Width);
            presenter.PreferredMinimumHeight = Math.Min((int)(MinimumHeightInDips * scale), screen.Height);
        }

        _page = new MainPage(viewModel);
        PageHost.Content = _page;

        // Only while the window is in front, so that nothing is sent during a game.
        _follow.Tick += (_, _) => _ = viewModel.FollowActiveProfileAsync();
        Activated += OnActivated;

        // This one also runs while the window is hidden. It asks Windows only, and the keyboard hears of it when a game on the list came or went.
        _watch = DispatcherQueue.CreateTimer();
        _watch.Interval = BetweenLooksAtFront;
        _watch.Tick += (_, _) => _ = viewModel.IsWatchingGames ? viewModel.SwitchForGameAsync(_front.Find()) : Task.CompletedTask;
        _watch.Start();
        AppWindow.Closing += OnClosing;
        viewModel.Result.PropertyChanged += OnResultChanged;
    }

    public MainViewModel ViewModel { get; }

    /// <summary>Starts with only the tray icon.</summary>
    public void StartInTray() => TrayIcon.ForceCreate(enablesEfficiencyMode: false);

    [RelayCommand]
    public void ShowFromTray()
    {
        AppWindow.Show();
        Activate();
    }

    /// <summary>Shows a profile file that the command line tool was asked to open.</summary>
    public void Suggest(string path)
    {
        ShowFromTray();
        _ = _page.ShowSuggestionAsync(path);
    }

    /// <summary>The same as Quit in the tray menu, unless that is already waiting for a save or an answer.</summary>
    public void QuitIfIdle()
    {
        if (QuitCommand.CanExecute(null))
        {
            QuitCommand.Execute(null);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [RelayCommand]
    private async Task QuitAsync()
    {
        await ViewModel.WaitForSaveAsync();
        if (ViewModel.HasUnsavedChanges)
        {
            ShowFromTray();
            if (!await _page.ConfirmLosingChangesAsync("Quit without saving?", "Quit"))
            {
                return;
            }
        }

        await ViewModel.StopAsync();
        TrayIcon.Dispose();
        Application.Current.Exit();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        ViewModel.IsInFront = args.WindowActivationState != WindowActivationState.Deactivated;
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            _follow.Stop();
            return;
        }

        _ = ViewModel.FollowActiveProfileAsync();
        _follow.Start();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        _follow.Stop();
        sender.Hide();
    }

    private void OnResultChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A backup started from the tray has no window to show its result in.
        if (e.PropertyName == nameof(MainViewModel.Result.Outcome) && ViewModel.Result.Outcome != BackupOutcome.None && !AppWindow.IsVisible)
        {
            TrayIcon.ShowNotification(
                ViewModel.Result.Title,
                ViewModel.Result.Detail,
                ViewModel.Result.Outcome == BackupOutcome.Saved ? NotificationIcon.Info : NotificationIcon.Warning);
        }
    }
}
