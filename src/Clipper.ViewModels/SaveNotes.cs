using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>What the page says next to its save buttons and above the keyboard.</summary>
internal static class SaveNotes
{
    /// <param name="changes">How many changes aren't saved, or null when nothing was changed.</param>
    /// <param name="blocked">Why they can't be saved to the keyboard, or null.</param>
    public static string Unsaved(int? changes, string? blocked, bool isBackup) => string.Join(" ", (string[])
    [
        .. changes is null ? [] : (string[])[changes == 1 ? "1 change not saved." : $"{changes} changes not saved."],
        .. blocked is null || (changes is null && !isBackup) ? [] : (string[])[blocked],
    ]);

    public static string CutOff(DateTimeOffset startedAt) =>
        $"The save on {startedAt.ToLocalTime():f} was cut off, so the keyboard may have the old version or the new one. The old one is in the backup from before it.";

    /// <summary>About lighting layers that can freeze the keyboard, or two empty texts.</summary>
    /// <param name="stored">The selected profile as the keyboard has it, or null.</param>
    public static (string Title, string Text) Layers(Profile? stored, bool mayHaveLeftover) => LightingLimits.HasTooManyLayers(stored)
        ? ($"This profile has {stored!.Lighting.Value!.Layers.Count} lighting layers",
            $"The keyboard can only clear {LightingLimits.MaxLayers}, so it may freeze at the next save or when you change profiles. Save this profile with {LightingLimits.MaxLayers} colours and effects or fewer. Then unplug the keyboard and plug it in again.")
        : mayHaveLeftover
            ? ("Unplug the keyboard and plug it in again", "This clears a lighting layer that the old version of a profile may have left running. Until then the keyboard may still freeze.")
            : ("", "");
}
