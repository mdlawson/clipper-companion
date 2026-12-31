using Windows.ApplicationModel;

namespace ClipperCompanion;

/// <summary>Whether Windows starts the app when the person signs in. Windows keeps this setting, and Task Manager shows it as well.</summary>
/// <param name="isPretended">For the simulated keyboard: nothing in Windows is changed, because Windows would start the app with the real one.</param>
public sealed class StartWithWindows(bool isPretended)
{
    private const string TaskId = "StartWithWindows"; // as in Package.appxmanifest

    private bool _pretended;

    /// <summary>Whether it is on, and why it can't be changed here or an empty text.</summary>
    public async Task<(bool IsOn, string Locked)> ReadAsync() => isPretended ? (_pretended, "") : Describe((await StartupTask.GetAsync(TaskId)).State);

    public async Task<(bool IsOn, string Locked)> ChangeAsync(bool isOn)
    {
        if (isPretended)
        {
            _pretended = isOn;
            return (isOn, "");
        }

        StartupTask task = await StartupTask.GetAsync(TaskId);
        if (isOn)
        {
            return Describe(await task.RequestEnableAsync());
        }

        task.Disable();
        return Describe(task.State);
    }

    private static (bool IsOn, string Locked) Describe(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => (true, ""),
        StartupTaskState.EnabledByPolicy => (true, "Your organization set this."),
        StartupTaskState.DisabledByPolicy => (false, "Your organization turned this off."),
        StartupTaskState.DisabledByUser => (false, "This was turned off in Windows. Turn it on in Settings, Apps, Startup."),
        _ => (false, ""),
    };
}
