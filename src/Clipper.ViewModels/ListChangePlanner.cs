using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>Works out what creating, copying, deleting, moving or choosing a profile would do. The page shows it and asks, and nothing is changed before that.</summary>
internal static class ListChangePlanner
{
    /// <summary>A new profile from a file: what the file leaves out is plain.</summary>
    /// <param name="keyboard">Null when it isn't connected, or busy.</param>
    public static PlannedListChange PlanSuggested(ProfileDocument suggested, ProfileSource? keyboard, ProfileListSaver saver)
    {
        const string Title = "Create the suggested profile?";
        if (keyboard is not { } source || source.StoredFileOf(FileReferences.ProfileListId) is not { } list
            || source.Entries.Where(entry => source.IsEditable(entry.FileId)).Select(entry => source.EditsOf(entry.FileId)).FirstOrDefault(edits => edits?.Original.Document.CanChangeActions == true) is not { Original: var basis })
        {
            return Refused("Connect the keyboard first. At least one profile on it has to be one that this app can read completely.");
        }

        if (source.Entries.Count >= ProfileListSaver.MaxProfiles)
        {
            return Refused($"The keyboard has room for {ProfileListSaver.MaxProfiles} profiles, and has them all. Delete one first.");
        }

        try
        {
            string[] names = [.. source.Entries.Select((entry, i) => entry.Profile?.Name ?? $"Profile {i + 1}")];
            string name = NewProfiles.FreeName(suggested.Name?.Trim() is { Length: > 0 } wanted ? wanted : $"Profile {names.Length + 1}", names, source.Model);
            StoredProfile plain = NewProfiles.Plain(basis, $"Profile {names.Length + 1}");
            ProfileDocument document = suggested.Copy();
            document.Name = name;
            StoredProfile created = ProfileEditor.Apply(plain, document);
            return saver.ProblemOf(created) is { } notYet ? Refused(notYet) : new PlannedListChange(Title, null, ProfileListChange.Create(list, created), name,
            [
                new Detail("New profile", $"{name}, in place {names.Length + 1}"),
                .. ProfileChanges.Describe(plain.Document, created.Document, basis.Layout).Where(change => change.Name != "Name"),
                new Detail("Everything else", "As in any new profile"),
            ]);
        }
        catch (InvalidDataException e)
        {
            return Refused(e.Message);
        }

        static PlannedListChange Refused(string reason) => new(Title, reason, null, "", []);
    }

    /// <param name="keyboard">Null when it isn't connected, or busy.</param>
    /// <param name="opened">The backup on show, or null.</param>
    /// <param name="entries">The profiles on show.</param>
    /// <param name="index">The selected one, or -1.</param>
    /// <param name="shown">The changes made to the selected profile, or null when it can't be edited.</param>
    public static PlannedListChange Plan(ListChangeKind kind, ProfileSource? keyboard, ProfileSource? opened, IReadOnlyList<ProfileEntry> entries, int index, ProfileEdits? shown, ProfileListSaver saver)
    {
        string title = kind switch
        {
            ListChangeKind.New => "Create a new profile?",
            ListChangeKind.Copy => "Copy this profile?",
            ListChangeKind.Use => $"Use “{Selected()}” now?",
            ListChangeKind.MoveUp => $"Move “{Selected()}” up?",
            ListChangeKind.MoveDown => $"Move “{Selected()}” down?",
            _ => $"Delete “{Selected()}” from the keyboard?",
        };
        if (keyboard is not { } source || source.StoredFileOf(FileReferences.ProfileListId) is not { } list || index < 0 || index >= entries.Count)
        {
            return Refused("Connect the keyboard and choose a profile first.");
        }

        ushort id = entries[index].FileId;
        if (kind is ListChangeKind.Use or ListChangeKind.MoveUp or ListChangeKind.MoveDown)
        {
            int place = index + (kind == ListChangeKind.MoveUp ? -1 : 1);
            if (opened is not null)
            {
                return Refused("Only profiles on the keyboard can be used or moved.");
            }

            if (kind != ListChangeKind.Use && (place < 0 || place >= entries.Count))
            {
                return Refused("There is no other place for this profile.");
            }

            ProfileListChange change = kind == ListChangeKind.Use ? ProfileListChange.Use(list, id) : ProfileListChange.Move(list, id, place);
            return saver.ProblemOf(change) is { } locked ? Refused(locked) : new PlannedListChange(title, null, change, Selected(), kind == ListChangeKind.Use
                ? [new Detail("Now in use", source.Settings.ActiveProfile is { } now && now < entries.Count ? NameOf(entries, now) : "Unknown"), new Detail("Afterwards", Selected())]
                : [new Detail(Selected(), $"{KeysFor(index)} → {KeysFor(place)}"), new Detail(NameOf(entries, place), $"{KeysFor(place)} → {KeysFor(index)}")]);
        }

        if (kind == ListChangeKind.Delete)
        {
            if (opened is not null || source.StoredFileOf(id) is not { } file)
            {
                return Refused("Only profiles on the keyboard can be deleted.");
            }

            string name = Selected();
            return ProfileListSaver.DeleteProblem(index, entries.Count, source.Settings.ActiveProfile) is { } reason ? Refused(reason) : saver.ProblemOf(ProfileListChange.Delete(list, id, file)) is { } notNow ? Refused(notNow) : new PlannedListChange(
                title, null, ProfileListChange.Delete(list, id, file), name,
                [new Detail("Deleted", name), new Detail("Afterwards", "Profiles below it move up one place. To bring it back, open the backup and choose “Copy to a new profile”.")]);
        }

        if (source.Entries.Count >= ProfileListSaver.MaxProfiles)
        {
            return Refused($"The keyboard has room for {ProfileListSaver.MaxProfiles} profiles, and has them all. Delete one first.");
        }

        if (shown is not { } edits || !(opened ?? source).IsEditable(id))
        {
            return Refused("This profile can't be read, so nothing can be made from it. Choose another one.");
        }

        if (edits.Original.Layout.Model != source.Model)
        {
            return Refused($"This backup is from a {edits.Original.Layout.Model.Name}, and the keyboard is a {source.Model.Name}. Save the profile to a file, and open that on a profile of the keyboard.");
        }

        try
        {
            string[] names = [.. Enumerable.Range(0, source.Entries.Count).Select(i => NameOf(source.Entries, i))];
            StoredProfile original = edits.Original;
            bool isCopy = kind == ListChangeKind.Copy;
            string name = NewProfiles.FreeName(isCopy ? original.Name : $"Profile {names.Length + 1}", names, source.Model);
            StoredProfile created = isCopy ? NewProfiles.Copy(original, name) : NewProfiles.Plain(original, name);
            if (saver.ProblemOf(created) is { } notYet)
            {
                return Refused(notYet);
            }

            return new PlannedListChange(title, null, ProfileListChange.Create(list, created), name,
            [
                new Detail("New profile", $"{name}, in place {names.Length + 1}"),
                new Detail("Contents", !isCopy ? "Standard keys and press distances, with a moving rainbow"
                    : edits.IsChanged ? $"The same as “{original.Name}”, without the changes that aren't saved" : $"The same as “{original.Name}”"),
            ]);
        }
        catch (InvalidDataException e)
        {
            return Refused(e.Message);
        }

        PlannedListChange Refused(string reason) => new(title, reason, null, "", []);

        string Selected() => index < 0 || index >= entries.Count ? "" : NameOf(entries, index);

        string KeysFor(int place) => keyboard?.Model.ProfileKeys is { } letters ? $"Fn+{letters[place]}" : $"place {place + 1}";

        static string NameOf(IReadOnlyList<ProfileEntry> entries, int place) => entries[place].Profile?.Name ?? $"Profile {place + 1}";
    }
}
