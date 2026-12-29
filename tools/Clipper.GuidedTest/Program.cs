using System.Diagnostics;
using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Formats;
using Clipper.GuidedTest;
using Clipper.Hid;

if (args is not (["--real-keyboard"] or ["--simulate"]))
{
    Console.WriteLine("Use --real-keyboard to test your keyboard, or --simulate to see how it goes without one.");
    return 2;
}

if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.WriteLine("Run this in a terminal window, because it asks questions.");
    return 2;
}

bool isReal = args[0] == "--real-keyboard";
string folder = Path.Combine(FindRepository(), "reports", isReal ? "guided-test" : "guided-test-simulated");
Directory.CreateDirectory(folder);
FileStream only;
try
{
    only = new FileStream(Path.Combine(folder, "running"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
}
catch (IOException)
{
    Console.WriteLine("This test is already running in another window.");
    return 2;
}

using (only)
{
    KeyboardConnector keyboard;
    Action<int>? switchProfile = null;
    if (isReal)
    {
        keyboard = new UsbKeyboard();
    }
    else
    {
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles();
        keyboard = simulated;
        switchProfile = simulated.SwitchProfile;
        File.Delete(Path.Combine(folder, "to-put-back.json")); // the simulated keyboard starts new each time
    }

    Func<IReadOnlyList<string>> others = isReal ? FindOthers : () => [];
    var saver = new ProfileSaver(keyboard, Path.Combine(folder, "Saves"), Path.Combine(folder, "Unfinished"), others, Path.Combine(folder, "SaveLogs"));
    Console.WriteLine(isReal ? "Guided test on your real keyboard" : "Guided test on a SIMULATED keyboard: your keys do what they always do");
    Console.WriteLine("It changes one profile, asks you to try some keys, and puts the profile back. Nothing is saved without your yes.");
    Console.WriteLine("Ctrl+C stops at any question. Closing this window stops too, but then the profile is only put back at the next start.");
    Console.WriteLine();
    return new GuidedRun(keyboard, saver, folder, new TerminalScreen(), others, switchProfile).Run() ? 0 : 1;
}

static IReadOnlyList<string> FindOthers()
{
    Process[] apps = Process.GetProcessesByName("Clipper.App");
    foreach (Process app in apps)
    {
        app.Dispose();
    }

    return [.. OtherPrograms.Find(), .. apps.Length > 0 ? (string[])["Clipper Companion"] : []];
}

static string FindRepository()
{
    for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
    {
        if (File.Exists(Path.Combine(at.FullName, "Clipper.slnx")))
        {
            return at.FullName;
        }
    }

    throw new InvalidOperationException("Run this from its build folder in the repository.");
}
