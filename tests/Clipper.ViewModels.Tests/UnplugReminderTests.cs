using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class UnplugReminderTests
{
    [Fact]
    public void TheMessageGoesOnceItWasUnplugged()
    {
        (var reminder, var result) = (new UnplugReminder(), new ResultMessage());
        result.Say("Saved", "Unplug it", BackupOutcome.SavedWithProblems);
        reminder.StartAgain(leavesLayer: true);
        reminder.Expect("Unplug it", isDone: false);
        reminder.KeyboardAnswered(result);
        Assert.Equal((true, BackupOutcome.SavedWithProblems), (reminder.MayHaveLeftover, result.Outcome)); // it was never gone

        reminder.KeyboardIsGone();
        reminder.KeyboardAnswered(result);
        Assert.Equal((false, BackupOutcome.None), (reminder.MayHaveLeftover, result.Outcome));
    }

    [Fact]
    public void AnotherMessageStays()
    {
        (var reminder, var result) = (new UnplugReminder(), new ResultMessage());
        reminder.Expect("Unplug it", isDone: true);
        result.Say("Backup saved", "somewhere", BackupOutcome.Saved);
        reminder.KeyboardAnswered(result);
        Assert.Equal(BackupOutcome.Saved, result.Outcome);
    }

    [Fact]
    public void UnpluggingBeforeASaveDoesNotCount()
    {
        (var reminder, var result) = (new UnplugReminder(), new ResultMessage());
        reminder.KeyboardIsGone();
        reminder.StartAgain(leavesLayer: true);
        reminder.KeyboardAnswered(result);
        Assert.True(reminder.MayHaveLeftover);
    }
}
