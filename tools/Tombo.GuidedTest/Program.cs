using System.Diagnostics;
using Tombo.Core.Simulation;
using Tombo.Core;
using Tombo.Formats;
using Tombo.GuidedTest;
using Tombo.Hid;

int session = args is [_] ? 1 : args is [_, [.. "--session=", >= '1' and <= '7' and var number]] ? number - '0' : 0;
if (session == 0 || args[0] is not ("--real-keyboard" or "--simulate"))
{
    Console.WriteLine("Use --real-keyboard to test your keyboard, or --simulate to see how it goes without one. Then, if you like, one of these:");
    Console.WriteLine("  --session=1  names, keys, tap and hold and other things that worked before (the default)");
    Console.WriteLine("  --session=2  a macro that repeats while its key is held, and the settings outside the profiles");
    Console.WriteLine("  --session=3  creating and deleting a profile");
    Console.WriteLine("  --session=4  only Game Mode, with its press distance and the animation when it is switched");
    Console.WriteLine("  --session=5  animated effects on some keys, with still colours on the others");
    Console.WriteLine("  --session=6  turning the game controller on and off, without any keys for it");
    Console.WriteLine("  --session=7  keys that are parts of the game controller, in one profile");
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

// Shared with tests/ui/ui-tests.ps1, whose windows could take the focus while someone answers here. Each refuses to start while the other runs.
FileStream only;
try
{
    only = new FileStream(Path.Combine(folder, "..", "running"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
}
catch (IOException)
{
    Console.WriteLine("Please wait: the screen tests are running, or this test is already open in another window. Start it again when that is done.");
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
        foreach (string mark in Directory.GetFiles(folder, "*to-put-back.json"))
        {
            File.Delete(mark); // the simulated keyboard starts new each time
        }
    }

    Func<IReadOnlyList<string>> others = isReal ? FindOthers : () => [];
    var saver = new ProfileSaver(keyboard, Path.Combine(folder, "Saves"), Path.Combine(folder, "Unfinished"), others, Path.Combine(folder, "SaveLogs"));
    Console.WriteLine(isReal ? "Guided test on your real keyboard" : "Guided test on a SIMULATED keyboard: your keys do what they always do");
    Console.WriteLine("It changes something, asks you to try it, and puts back what was there. Nothing is saved without your yes.");
    Console.WriteLine("Ctrl+C stops at any question. Closing this window stops too, but then things are only put back at the next start.");
    Console.WriteLine();
    var settingsSaver = new SettingsSaver(keyboard, Path.Combine(folder, "Saves"), others);
    var listSaver = new ProfileListSaver(keyboard, Path.Combine(folder, "Saves"), saver.Unfinished, others);
    var guide = new Guide(keyboard, folder, new TerminalScreen(), others, switchProfile);
    return Sessions.Make(session, guide, saver, settingsSaver, listSaver).Run() ? 0 : 1;
}

static IReadOnlyList<string> FindOthers()
{
    Process[] apps = Process.GetProcessesByName("Tombo.App");
    foreach (Process app in apps)
    {
        app.Dispose();
    }

    return [.. OtherPrograms.Find(), .. apps.Length > 0 ? (string[])["Tombo"] : []];
}

static string FindRepository()
{
    for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
    {
        if (File.Exists(Path.Combine(at.FullName, "Tombo.slnx")))
        {
            return at.FullName;
        }
    }

    throw new InvalidOperationException("Run this from its build folder in the repository.");
}
