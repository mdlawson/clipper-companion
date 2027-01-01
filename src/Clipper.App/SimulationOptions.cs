using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Formats;
using Microsoft.UI.Xaml;
using Windows.Storage;

namespace ClipperCompanion;

/// <summary>Launch options for UI tests: --simulate, --simulate=missing, --simulate=conflict, --simulate=freeze, --simulate=sixlayers, --simulate=switching, --simulate=vanguard or --simulate=replug, --theme=light or --theme=dark, and --tray to start as Windows would.</summary>
internal sealed record SimulationOptions(string Mode, ElementTheme Theme, bool IsInTray)
{
    private const string Option = "--simulate";

    public string BackupFolder => Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "SimulatedBackups");

    /// <summary>Stands for Documents, where earlier versions put backups.</summary>
    public string OldBackupFolder => Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "SimulatedDocuments");

    /// <summary>Where unfinished saves are remembered.</summary>
    public string StateFolder => Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "SimulatedState");

    public static SimulationOptions? Parse(string[] arguments)
    {
        string? argument = arguments.FirstOrDefault(a => a.StartsWith(Option, StringComparison.OrdinalIgnoreCase));
        ElementTheme theme = arguments.Contains("--theme=dark") ? ElementTheme.Dark : arguments.Contains("--theme=light") ? ElementTheme.Light : ElementTheme.Default;
        return argument is null ? null : new SimulationOptions(argument[Option.Length..].TrimStart('=').ToLowerInvariant(), theme, arguments.Contains("--tray"));
    }

    public SimulatedKeyboard CreateKeyboard()
    {
        // Slow enough that a backup takes a few seconds and its progress is visible.
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles(Mode == "conflict", TimeSpan.FromMilliseconds(15), Mode == "vanguard" ? KeyboardModel.VanguardPro96 : null);
        keyboard.IsConnected = Mode != "missing";
        if (Mode == "freeze")
        {
            keyboard.FreezeDuringNextSave();
        }

        if (Mode == "sixlayers")
        {
            keyboard.UseSixLayers();
        }

        if (Mode == "switching")
        {
            // As if somebody pressed Fn+W a while after the start.
            _ = Task.Delay(TimeSpan.FromSeconds(8)).ContinueWith(_ => keyboard.SwitchProfile(1), TaskScheduler.Default);
        }

        if (Mode == "replug")
        {
            _ = Task.Delay(TimeSpan.FromSeconds(8)).ContinueWith(_ => keyboard.ReplugAsync(TimeSpan.FromSeconds(5), unanswered: 2), TaskScheduler.Default);
        }

        return keyboard;
    }
}
