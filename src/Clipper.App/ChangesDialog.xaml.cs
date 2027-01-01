using Clipper.Formats;
using Microsoft.UI.Xaml.Controls;

namespace ClipperCompanion;

/// <summary>Shows what saving would change, and asks whether to go on.</summary>
public sealed partial class ChangesDialog : ContentDialog
{
    /// <param name="untried">Kinds of change that were only saved on the simulated keyboard so far.</param>
    /// <param name="untriedModel">What to know when nobody tried the app on this kind of keyboard, or an empty text.</param>
    /// <param name="mayFreeze">Adds a warning.</param>
    /// <param name="isDamaged">Whether that is because the stored profile can't be read.</param>
    /// <param name="hasBackup">False when no stored file changes, so that no backup is made.</param>
    public ChangesDialog(string title, IReadOnlyList<Detail> changes, IReadOnlyList<string> untried, string untriedModel, bool mayFreeze, bool isDamaged, string button = "Save to keyboard", bool hasBackup = true)
    {
        FreezeReason = (isDamaged
            ? "The stored profile is damaged, so it isn't known what the keyboard is running."
            : "A profile with more than five lighting layers can leave one running that the keyboard can't clear.")
            + " If the keyboard freezes, unplug it and plug it in again. Do that after a save that worked, too.";
        Untried = $"This save includes {string.Join(", ", untried)}. It has only been tested on the simulated keyboard.";
        UntriedModel = untriedModel;
        HasUntried = untried.Count > 0;
        MayFreeze = mayFreeze;
        Note = $"Close Web Hub first.{(hasBackup ? " A backup is saved before anything changes." : "")} Until it is done, don't type on the keyboard or unplug it.";
        Changes = changes.Count > 0 ? changes : [new Detail("Press distances", "Repaired: 2.0 mm for all keys")];
        InitializeComponent();
        Title = title;
        PrimaryButtonText = mayFreeze || HasUntriedModel ? "Save anyway" : button;
    }

    public IReadOnlyList<Detail> Changes { get; }

    public string Note { get; }

    public string Untried { get; }

    public bool HasUntried { get; }

    public string UntriedModel { get; }

    public bool HasUntriedModel => UntriedModel.Length > 0;

    public bool MayFreeze { get; }

    public string FreezeReason { get; }
}
