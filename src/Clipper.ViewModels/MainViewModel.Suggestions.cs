using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>Profiles that the command line tool or a file suggests. Here they only reach the editor and the person's list of games, after the person agreed in the dialog.</summary>
public sealed partial class MainViewModel
{
    private const string NoPlace = "Connect the keyboard first, and close a backup that is open. Then open the suggestion again.";

    /// <summary>Gets a suggestion ready to be shown, or says why that isn't possible.</summary>
    public async Task<SuggestionViewModel?> ReadSuggestionAsync(string path)
    {
        ProfileDocument document;
        try
        {
            string text = await Task.Run(() => File.ReadAllText(path));
            document = ProfileDocument.Parse(text);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Files.Error = e.Message;
            return null;
        }

        if (_opened is not null || State != ConnectionState.Connected || IsSaving || _onKeyboard is not { } source)
        {
            Files.Error = NoPlace;
            return null;
        }

        Files.Error = "";
        SuggestionTarget[] stored = [.. source.Entries.Where(entry => source.IsEditable(entry.FileId)).Select(entry => new SuggestionTarget(entry.FileId, source.EditsOf(entry.FileId)!.Preview.Name))];
        SuggestionTarget[] all = source.Entries.Count < ProfileListSaver.MaxProfiles ? [new SuggestionTarget(null, "A new profile"), .. stored] : stored;
        SuggestionTarget? first = stored.FirstOrDefault(target => target.Name.Equals(document.Name?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(target => target.Id is null);
        SuggestedProgram[] programs = [.. (document.Programs ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Select(program => new SuggestedProgram(program,
            _switcher.Rules.Find(program) is { } rule ? source.Entries.FirstOrDefault(entry => entry.FileId == rule.ProfileId)?.Profile?.Name : null))];
        return new SuggestionViewModel(document, path, all, first, programs, _switcher.Rules.IsOn, target => Preview(source, document, target));
    }

    /// <summary>What creating a profile from it would do. The page shows it and asks.</summary>
    public PlannedListChange PlanSuggestedProfile(SuggestionViewModel suggestion) =>
        ListChangePlanner.PlanSuggested(suggestion.Document, State == ConnectionState.Connected && !IsSaving && _opened is null ? _onKeyboard : null, _listSaver);

    /// <summary>Puts a suggestion into the editor, where Undo takes it back. Only the page calls this, when the person pressed the button for it.</summary>
    public async Task EditSuggestionAsync(SuggestionViewModel suggestion)
    {
        int index = _opened is null ? _entries.ToList().FindIndex(entry => entry.FileId == suggestion.Target?.Id) : -1;
        if (suggestion.Target?.Id is not { } id || index < 0 || IsSaving)
        {
            Files.Error = NoPlace;
            return;
        }

        IsSettingsShown = false;
        SelectedIndex = index;
        Viewer.Change(edits => edits.Open(suggestion.Document));
        if (Viewer.EditProblem.Length == 0 && Viewer.Edits is not null)
        {
            await Games.AddSuggestedAsync(suggestion.ChosenPrograms, id);
        }
    }

    private SuggestionPreview Preview(ProfileSource source, ProfileDocument document, SuggestionTarget target)
    {
        if (target.Id is not { } id)
        {
            PlannedListChange plan = ListChangePlanner.PlanSuggested(document, source, _listSaver);
            return new SuggestionPreview(plan.Details, plan.Problem ?? "", ReplacesEdits: false);
        }

        ProfileEdits now = source.EditsOf(id)!;
        try
        {
            var edits = new ProfileEdits(now.Original);
            edits.Open(document);
            IReadOnlyList<Detail> changes = ProfileChanges.Describe(now.Original.Document, edits.Document, now.Original.Layout);
            return new SuggestionPreview(changes.Count > 0 ? changes : [new Detail("No change", "The profile is like this already")], edits.LightingProblem ?? "", now.IsChanged);
        }
        catch (InvalidDataException e)
        {
            return new SuggestionPreview([], e.Message, now.IsChanged);
        }
    }
}
