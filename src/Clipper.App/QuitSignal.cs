using Windows.ApplicationModel;

namespace ClipperCompanion;

/// <summary>
/// Lets tools/update-app.ps1 ask this copy of the app to quit, as if the person had chosen Quit in the tray menu: a save is finished first,
/// and unsaved changes are asked about.
/// </summary>
internal sealed class QuitSignal
{
    private readonly EventWaitHandle _signal;
    private readonly RegisteredWaitHandle _wait;

    /// <param name="asked">Called on another thread, each time it is asked.</param>
    public QuitSignal(bool isSimulated, Action asked)
    {
        // The script makes the same name from the package family.
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{Package.Current.Id.FamilyName}.Quit{(isSimulated ? ".Simulated" : "")}");
        _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => asked(), null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
