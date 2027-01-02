using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <param name="X">Position in units of one letter key.</param>
/// <param name="Height">In rows.</param>
public sealed record PlacedKey(byte Code, double X, int Row, double Width, double Height, KeyPicture Picture);

/// <summary>The profile on show: which view, which layout, which keys, and the changes made to it.</summary>
public sealed partial class ProfileViewModel : ObservableObject
{
    private ProfileEntry? _entry;
    private string? _editProblem;

    public ProfileViewModel()
    {
        Lighting = new LightingEditor(this);
        Assignments = new AssignmentEditor(this);
        Press = new PressEditor(this);
        Live = new LiveEditor(this);
        Controller = new ControllerEditor(this);
    }

    /// <summary>Raised after every change, undo and redo.</summary>
    public event EventHandler? Edited;

    public LightingEditor Lighting { get; }

    public AssignmentEditor Assignments { get; }

    public PressEditor Press { get; }

    public LiveEditor Live { get; }

    public ControllerEditor Controller { get; }

    public bool HasController => Profile?.Model.HasController == true;

    /// <summary>Null when the profile can only be looked at.</summary>
    public ProfileEdits? Edits { get; private set; }

    [ObservableProperty]
    public partial ProfileView View { get; set; }

    /// <summary>Which layer of the key assignments is on show: 0 for the keys on their own, 1 for the keys with Fn held.</summary>
    [ObservableProperty]
    public partial int LayerIndex { get; set; }

    /// <summary>0 for ISO, 1 for ANSI.</summary>
    [ObservableProperty]
    public partial int LayoutIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<byte> SelectedKeys { get; set; } = [];

    /// <summary>True when there is a profile to draw.</summary>
    [ObservableProperty]
    public partial bool HasProfile { get; private set; }

    /// <summary>False while saving, too.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(RedoCommand), nameof(DiscardCommand))]
    public partial bool CanEdit { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Changed { get; private set; } = "";

    /// <summary>What can't be shown, or an empty text.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>Why the last change was refused, or an empty text.</summary>
    [ObservableProperty]
    public partial string EditProblem { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PlacedKey> PlacedKeys { get; private set; } = [];

    [ObservableProperty]
    public partial string DetailsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<Detail> Details { get; private set; } = [];

    /// <summary>What saving would change.</summary>
    public IReadOnlyList<Detail> Changes => Edits is null ? [] : ProfileChanges.Describe(Edits.Original.Document, Edits.Document, Edits.Original.Layout);

    public bool IsFnLayer => Shown == ProfileView.FnLayer;

    private ProfileView Shown => View == ProfileView.Assignments && LayerIndex == 1 ? ProfileView.FnLayer : View;

    /// <summary>The keys that are on show.</summary>
    public KeyLayout Layout => (Profile?.Model ?? KeyboardModel.Clipper).Layout(LayoutIndex == 0);

    private Profile? Profile => Edits?.Preview ?? _entry?.Profile;

    private bool CanUndo => CanEdit && Edits?.CanUndo == true;

    private bool CanRedo => CanEdit && Edits?.CanRedo == true;

    private bool CanDiscard => CanEdit && Edits?.IsChanged == true;

    /// <param name="editProblem">Why it can't be edited, when <paramref name="edits"/> is null.</param>
    public void Show(ProfileEntry? entry, ProfileEdits? edits, string? editProblem)
    {
        _entry = entry;
        _editProblem = editProblem;
        Edits = edits;
        EditProblem = "";
        KeepSelectionOnBoard();
        Update();
    }

    public void SelectAll() => SelectedKeys = [.. Layout.InFileOrder];

    /// <summary>Makes a change, or shows why it isn't possible.</summary>
    public void Change(Action<ProfileEdits> change)
    {
        if (!CanEdit)
        {
            return;
        }

        try
        {
            change(Edits!);
            EditProblem = "";
        }
        catch (InvalidDataException e)
        {
            EditProblem = e.Message;
            RefreshSoon();
        }

        Update();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A control ignores a new value while it is still handling the last one, so this waits until it is done.</summary>
    public void RefreshSoon() => SynchronizationContext.Current?.Post(_ => RefreshEditors(), null);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Change(edits => edits.Undo());

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Change(edits => edits.Redo());

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard() => Change(edits => edits.Discard());

    partial void OnViewChanged(ProfileView value) => Update();

    partial void OnLayerIndexChanged(int value) => Update();

    partial void OnIsBusyChanged(bool value) => Update();

    partial void OnLayoutIndexChanged(int value)
    {
        KeepSelectionOnBoard();
        Update();
    }

    partial void OnSelectedKeysChanged(IReadOnlyList<byte> value)
    {
        UpdateDetails();
        RefreshEditors();
    }

    private void KeepSelectionOnBoard()
    {
        IReadOnlySet<byte> board = Layout.Keys;
        if (!SelectedKeys.All(board.Contains))
        {
            SelectedKeys = [.. SelectedKeys.Where(board.Contains)];
        }
    }

    private void Update()
    {
        Profile? profile = Profile;
        HasProfile = profile is not null;
        CanEdit = Edits is not null && !IsBusy;
        Title = _entry is null ? "" : profile?.Name ?? $"Profile {_entry.FileId}";
        Changed = profile switch
        {
            null => "",
            { ChangedAt: { } time } => $"Last changed {time.ToLocalTime():f}",
            _ => "No change time recorded",
        };
        Problem = profile is null
            ? _entry?.Problem ?? ""
            : string.Join("\n", (string[])
            [
                .. ProfileDescriptions.Problem(profile, Shown) is { } problem ? [problem] : (string[])[],
                .. profile.UnknownParts.Select(part => $"Unknown part: {part}"),
                .. Edits?.Original.HasStandInDistances == true
                    ? ["The press distances of this profile point at the wrong file on the keyboard. The 2.0 mm shown here is a stand-in. Saving the profile repairs it."] : (string[])[],
                .. _editProblem is { } reason ? [$"This profile can only be looked at: {reason}"] : (string[])[],
            ]);
        OnPropertyChanged(nameof(HasController));
        PlacedKeys = profile is null ? [] : [.. PlaceKeys(profile)];
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
        UpdateDetails();
        RefreshEditors();
    }

    private void RefreshEditors()
    {
        Lighting.Refresh();
        Assignments.Refresh();
        Press.Refresh();
        Live.Refresh();
        Controller.Refresh();
    }

    private void UpdateDetails()
    {
        Profile? profile = Profile;
        DetailsTitle = profile is null ? "" : SelectedKeys switch
        {
            [] => "Whole keyboard",
            [var key] => $"{Keys.SpokenName(key)} key",
            _ => $"{SelectedKeys.Count} keys",
        };
        Details = profile is null ? [] : SelectedKeys switch
        {
            [] => [.. ProfileDescriptions.Summary(profile, Shown, Layout), .. Shown == ProfileView.Controller && Edits is not null ? ControllerDescriptions.Of(Edits.Document.Controller ?? ControllerSettings.Standard) : []],
            [var key] => ProfileDescriptions.KeyDetails(profile, Shown, key),
            _ => [.. SelectedKeys.Select(key => (Key: key, Picture: ProfileDescriptions.Key(profile, Shown, key)))
                .Select(k => new Detail(Keys.SpokenName(k.Key), k.Picture.Caption.Length == 0 ? "Normal" : k.Picture.Caption.Replace("\n", ", "), k.Picture.Colour))],
        };
    }

    private IEnumerable<PlacedKey> PlaceKeys(Profile profile)
    {
        IReadOnlyList<IReadOnlyList<BoardKey>> rows = Layout.Rows;
        for (int row = 0; row < rows.Count; row++)
        {
            double x = 0;
            foreach (BoardKey key in rows[row])
            {
                if (key.Code != 0)
                {
                    yield return new PlacedKey(key.Code, x, row, key.Width, key.Height, ProfileDescriptions.Key(profile, Shown, key.Code));
                }

                x += key.Width;
            }
        }
    }
}
