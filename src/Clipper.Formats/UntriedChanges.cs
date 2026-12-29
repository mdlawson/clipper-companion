namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. What
/// worked is not listed: still colours, animated effects, a key that sends another key, and press distances. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    public static IReadOnlyList<string> Find(StoredProfile before, StoredProfile after)
    {
        ProfileDocument old = before.Document, wanted = after.Document;
        bool Differs(string section) => !old.HasSame(section, wanted);
        return
        [
            .. Differs("name") ? (string[])["renaming"] : [],
            .. Differs("indicators") ? (string[])["indicator colours"] : [],
            .. NewTargets(old, wanted).Any(to => Keys.MouseButtonOf(to) is not null || Keys.MediaKeyOf(to) is not null) ? (string[])["mouse or media keys"] : [],
            .. NewTargets(old, wanted).Any(to => to.Contains(" + ")) ? (string[])["key combinations"] : [],
            .. NewTargets(old, wanted).Contains(ProfileDocument.Nothing) ? (string[])["keys that do nothing"] : [],
            .. HasFnChange(old, wanted) ? (string[])["Fn keys"] : [],
            .. Differs("tapHold") ? (string[])["tap and hold"] : [],
            .. Differs("tapLock") ? (string[])["Tap Lock"] : [],
            .. Differs("macros") ? (string[])["macros and typed text"] : [],
            .. Differs("multiAction") ? (string[])["several actions on one key"] : [],
            .. Differs("rapidTrigger") ? (string[])["Rapid Trigger"] : [],
            .. Differs("flashTap") ? (string[])["FlashTap"] : [],
            .. before.HasStandInDistances ? (string[])["repairing press distances"] : [],
        ];
    }

    /// <summary>No setting outside the profiles was ever saved on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> Find(SettingsPlan plan) => plan.Kinds;

    /// <summary>No profile was ever created or deleted on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> ForList { get; } = ["a change to the list of profiles"];

    private static IEnumerable<string> NewTargets(ProfileDocument old, ProfileDocument wanted) =>
        (wanted.Remap ?? []).Where(entry => old.Remap?.TryGet(entry.Key, out string? before) != true || before != entry.Value).Select(entry => entry.Value);

    private static bool HasFnChange(ProfileDocument old, ProfileDocument wanted)
    {
        return !FnKeys(old).SequenceEqual(FnKeys(wanted));

        static IEnumerable<(string, string)> FnKeys(ProfileDocument document) => (document.Remap ?? [])
            .Where(entry => entry.Key.StartsWith("Fn+", StringComparison.OrdinalIgnoreCase)).Select(entry => (entry.Key, entry.Value)).Order();
    }
}
