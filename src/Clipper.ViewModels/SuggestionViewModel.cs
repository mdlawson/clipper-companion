using Clipper.Formats;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>Where a suggested profile can go.</summary>
/// <param name="Id">Null for a new profile.</param>
public sealed record SuggestionTarget(ushort? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A program that the suggested profile is for.</summary>
/// <param name="now">The profile it gets now, or null.</param>
public sealed partial class SuggestedProgram(string path, string? now) : ObservableObject
{
    public string Path { get; } = path;

    public string Name { get; } = System.IO.Path.GetFileName(path) + (now is null ? "" : $", now with “{now}”") + (File.Exists(path) ? "" : ", not found on this PC");

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = true;
}

/// <summary>What a suggestion would do to one profile.</summary>
/// <param name="Problem">Why it isn't possible, or an empty text.</param>
/// <param name="ReplacesEdits">Whether the profile has unsaved changes.</param>
public sealed record SuggestionPreview(IReadOnlyList<Detail> Changes, string Problem, bool ReplacesEdits);

/// <summary>A profile file that an agent or somebody else made, for the person to look at. Nothing here changes anything.</summary>
public sealed partial class SuggestionViewModel : ObservableObject
{
    private readonly Func<SuggestionTarget, SuggestionPreview> _preview;

    /// <param name="target">The one to start with, or null when the person has to choose.</param>
    public SuggestionViewModel(ProfileDocument document, string path, IReadOnlyList<SuggestionTarget> targets, SuggestionTarget? target, IReadOnlyList<SuggestedProgram> programs, bool isSwitchingOn, Func<SuggestionTarget, SuggestionPreview> preview)
    {
        _preview = preview;
        Document = document;
        File = path;
        Targets = targets;
        Programs = programs;
        ProgramsNote = programs.Count == 0 ? "" : "The keyboard switches to this profile without asking while a chosen program is in front."
            + (isSwitchingOn ? "" : " Switching for games is turned off now, so this starts when you turn it on.");
        Typed = ProfileDescriptions.Macros(document);
        Target = target;
    }

    public ProfileDocument Document { get; }

    public string File { get; }

    public string Title => $"Suggested profile{(Document.Name is { Length: > 0 } name ? $" “{name}”" : "")}";

    public string Note => Document.Note ?? "";

    /// <summary>Shown as text only: whoever made the file chose these addresses.</summary>
    public string Sources => string.Join("\n", Document.Sources ?? []);

    /// <summary>What macros and typed text do, in full.</summary>
    public IReadOnlyList<Detail> Typed { get; }

    public bool HasTyped => Typed.Count > 0;

    public IReadOnlyList<SuggestedProgram> Programs { get; }

    public string ProgramsNote { get; }

    public IReadOnlyList<SuggestionTarget> Targets { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoOn), nameof(Hint), nameof(Problem), nameof(Changes), nameof(ReplacesEdits))]
    public partial SuggestionTarget? Target { get; set; }

    public IReadOnlyList<Detail> Changes => Shown?.Changes ?? [];

    public string Problem => Shown?.Problem ?? "";

    public bool ReplacesEdits => Shown?.ReplacesEdits == true;

    public bool CanGoOn => Target is not null && Problem.Length == 0;

    /// <summary>What happens next.</summary>
    public string Hint => Target is null ? "Choose where it should go."
        : Target.Id is null ? "You are asked once more before the new profile is saved to the keyboard."
        : "This puts the changes into the editor. You can adjust them there, and nothing is saved before you press Save to keyboard.";

    public IReadOnlyList<string> ChosenPrograms => [.. Programs.Where(program => program.IsChosen).Select(program => program.Path)];

    private SuggestionPreview? Shown { get; set; }

    partial void OnTargetChanging(SuggestionTarget? value) => Shown = value is null ? null : _preview(value);
}
