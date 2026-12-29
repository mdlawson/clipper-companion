using Clipper.Core;

namespace Clipper.GuidedTest;

/// <summary>
/// Leads a person through trying kinds of change on a keyboard. It saves with the app's own savers and has no other way to write. Every
/// save, also one that puts something back, is shown first and needs a typed word.
/// </summary>
/// <param name="all">Every part there is, because one of an earlier run may still have to be put back.</param>
/// <param name="session">The parts to try now, in this order.</param>
public sealed class GuidedRun(Guide guide, IReadOnlyList<Part> all, IReadOnlyList<Part> session)
{
    private const string StartAgain = "Unplug the keyboard and plug it in again. Then start this program again with the same command: it first offers to put everything back.";

    private bool IsPutBack => !all.Any(part => part.MustPutBack);

    /// <summary>Returns true when the keyboard holds what it held before.</summary>
    public bool Run()
    {
        try
        {
            Directory.CreateDirectory(guide.Folder);
            if (IsPutBack && session.All(part => part.IsRefused))
            {
                guide.Screen.Say("A real keyboard still refuses everything in this session, so nothing was opened or changed. Use --simulate to see how it goes.");
                return true;
            }

            guide.WaitForOtherPrograms();
            if (IsPutBack || FinishLastRun())
            {
                foreach (Part part in session)
                {
                    if (!part.TryEverything())
                    {
                        break;
                    }
                }
            }
        }
        catch (StopRequestedException)
        {
            guide.Screen.Say("Stopped.");
        }
        catch (Exception e) when (e is KeyboardException or IOException or InvalidDataException or UnauthorizedAccessException or CommandNotAllowedException or ArgumentException)
        {
            guide.Screen.Say($"STOPPED: {e.Message}");
        }

        if (!IsPutBack)
        {
            guide.Screen.Say($"What was there before was NOT put back yet. {StartAgain}");
        }

        if (guide.HasResults)
        {
            guide.Record("everything put back and compared", IsPutBack ? "yes" : "NO");
            guide.Report();
        }

        return IsPutBack;
    }

    /// <summary>Returns true when that worked and the person wants to go on.</summary>
    private bool FinishLastRun()
    {
        guide.Screen.Say("The last run ended before everything was put back.");
        guide.Screen.Ask("Unplug the keyboard, plug it in again, wait for its lights, and press Enter.");
        return all.Where(part => part.MustPutBack).ToArray().All(part => part.PutBack())
            && guide.Screen.Ask("Type yes to start the test from the beginning, or press Enter to finish.") == "yes";
    }
}
