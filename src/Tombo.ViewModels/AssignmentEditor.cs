using System.Collections.ObjectModel;
using Tombo.Formats;

namespace Tombo.ViewModels;

public sealed partial class AssignmentEditor : EditorViewModel
{
    private const string NormalJob = "Its normal job";
    private const string FnMacro = "Macro";
    private const string BuiltInJob = "Its built-in function";

    private static readonly (AssignmentKind Kind, string Name)[] Kinds =
    [
        (AssignmentKind.Normal, NormalJob), (AssignmentKind.Remap, "Sends something else"), (AssignmentKind.TapHold, "Tap and hold"),
        (AssignmentKind.TapLock, "Tap Lock"), (AssignmentKind.Macro, "Macro"), (AssignmentKind.Text, "Types text"), (AssignmentKind.MultiAction, "Several actions"),
    ];

    private MacroRecorder? _recorder;
    private byte _recordingKey;

    /// <summary>What was typed but refused, so that it can be corrected. It lasts until something else changes.</summary>
    private (ProfileDocument Document, byte Key, string Text)? _refused;

    public AssignmentEditor(ProfileViewModel owner)
        : base(owner)
    {
        Kind = new Choice(name => Change(edits => edits.SetKind(Key, Kinds.First(kind => kind.Name == name).Kind)));
        Sends = new Choice(name => Change(edits => edits.SetRemap(Key, name)));
        WithFn = new Choice(name =>
        {
            if (name != FnMacro)
            {
                Change(edits => edits.SetWithFn(Key, name == BuiltInJob ? null : name));
            }
        });
        Tap = new Choice(name => ChangeTapHold(both => both with { Tap = name }));
        Hold = new Choice(name => ChangeTapHold(both => both with { Hold = name }));
    }

    public Choice Kind { get; }

    public Choice Sends { get; }

    public Choice WithFn { get; }

    public Choice Tap { get; }

    public Choice Hold { get; }

    public ObservableCollection<ActionRow> Actions { get; } = [];

    /// <summary>What a key does on its own can be changed.</summary>
    public bool CanEdit => !IsFnLayer && Edits?.Document.CanChangeActions == true && Selected is [var key] && !Edits.Model.KeysWithoutActions.Contains(key);

    /// <summary>What a key does with Fn can be changed.</summary>
    public bool CanEditWithFn => IsFnLayer && Edits?.Document.CanChangeActions == true && Selected is [var key] && !Edits.Model.Fn.IsFixed(key);

    /// <summary>What the symbols on the keys mean, while no key is selected.</summary>
    public bool IsLegendShown => IsFnLayer && Selected.Count == 0;

    public string BuiltInText => !CanEditWithFn ? ""
        : Edits!.Model.Fn.BuiltIn(Key) is { } fn ? $"Built in: Fn+{Keys.Label(Key)} will {fn.Action}."
        : $"Fn+{Keys.Label(Key)} has no built-in function.";

    /// <summary>What the key loses, or an empty text.</summary>
    public string ReplacedText => !CanEditWithFn || !HasFnChange || Edits!.Model.Fn.BuiltIn(Key) is not { } fn ? ""
        : $"Fn+{Keys.Label(Key)} will no longer {fn.Action}.";

    public bool CanResetFn => CanEditWithFn && HasFnChange;

    public bool CanTurnOffFn => CanEditWithFn && Edits!.Model.Fn.BuiltIn(Key) is not null && Edits!.WithFn(Key) != ProfileDocument.Nothing;

    /// <summary>What to do first, or why nothing can be changed.</summary>
    public string Help => Edits is null ? "This profile can only be looked at."
        : !Edits.Document.CanChangeActions ? "This profile has key actions this app does not know. They are all kept as they are."
        : Selected.Count == 0 ? IsFnLayer ? "Select a key to change what it does with Fn held." : "Select a key to change what it does."
        : Selected.Count > 1 ? "Select a single key to change what it does."
        : Edits.Model.KeysWithoutActions.Contains(Key) && !IsFnLayer || Key == Keys.Fn ? $"The {Keys.Label(Key)} key can't be changed."
        : IsFnLayer && Edits!.Model.Fn.IsFixed(Key) ? $"What {Keys.Label(Key)} does with Fn can't be changed. The keyboard uses it to {Edits!.Model.Fn.BuiltIn(Key)!.Action}."
        : "";

    public bool IsRemap => CanEdit && CurrentKind == AssignmentKind.Remap;

    public bool IsTapHold => CanEdit && CurrentKind == AssignmentKind.TapHold;

    public bool IsTapLock => CanEdit && CurrentKind == AssignmentKind.TapLock;

    public bool IsMacro => CanEdit && CurrentKind == AssignmentKind.Macro;

    public bool IsText => CanEdit && CurrentKind == AssignmentKind.Text;

    public bool IsMultiAction => CanEdit && CurrentKind == AssignmentKind.MultiAction;

    /// <summary>One step on each line.</summary>
    public string MacroSteps
    {
        get => _recorder is not null ? Lines(_recorder.Steps) : !IsMacro ? "" : RefusedText ?? Lines(Macro!.Steps!);
        set
        {
            string text = value.ReplaceLineEndings("\n");
            if (_recorder is null && IsMacro && text != MacroSteps.ReplaceLineEndings("\n"))
            {
                ChangeText(text, edits => edits.SetMacro(Key, text.Split('\n'), Macro!.IsWhileHeld));
            }
        }
    }

    public bool? IsWhileHeld
    {
        get => Macro?.IsWhileHeld == true;
        set
        {
            if (IsMacro && value != IsWhileHeld)
            {
                Change(edits => edits.SetMacro(Key, Macro!.Steps!, value == true));
            }
        }
    }

    public bool IsRecording => _recorder is not null;

    public string RecordText => IsRecording ? "Stop recording" : "Record";

    public string TypedText
    {
        get => !IsText ? "" : RefusedText ?? Macro!.Text!;
        set
        {
            if (IsText && value != TypedText)
            {
                ChangeText(value, edits => edits.SetText(Key, value));
            }
        }
    }

    public double DeepAt
    {
        get => MultiAction?.DeepAt ?? double.NaN;
        set => ChangeNumber(value, DeepAt, edits => edits.SetMultiAction(Key, MultiAction! with { DeepAt = value }));
    }

    public bool CanAddAction => MultiAction?.Actions.Count < ProfileEdits.MaxActions;

    public double HoldMs
    {
        get => TapHold?.HoldMs ?? double.NaN;
        set => ChangeNumber(value, HoldMs, _ => ChangeTapHold(both => both with { HoldMs = (int)Math.Round(value) }));
    }

    public bool? IsHeldByOtherKey
    {
        get => TapHold?.IsHeldByOtherKey == true;
        set
        {
            if (value != IsHeldByOtherKey)
            {
                ChangeTapHold(both => both with { IsHeldByOtherKey = value == true });
            }
        }
    }

    private byte Key => Selected[0];

    private bool HasFnChange => Edits!.HasFnMacro(Key) || Edits.WithFn(Key) is not null;

    private MacroSettings? Macro => CanEdit && Edits!.Document.Macros!.TryGet(Keys.Label(Key), out MacroSettings? macro) ? macro : null;

    private MultiActionSettings? MultiAction => CanEdit && Edits!.Document.MultiAction!.TryGet(Keys.Label(Key), out MultiActionSettings? several) ? several : null;

    private string? RefusedText => _refused is { } refused && refused.Document == Edits!.Document && refused.Key == Key ? refused.Text : null;

    private AssignmentKind CurrentKind => Edits!.KindOf(Key);

    private TapHoldSettings? TapHold => CanEdit && Edits!.Document.TapHold!.TryGet(Keys.Label(Key), out TapHoldSettings? both) ? both : null;

    public void ResetFn() => Change(edits => edits.SetWithFn(Key, null));

    public void TurnOffFn() => Change(edits => edits.SetWithFn(Key, ProfileDocument.Nothing));

    public void AddAction() => Change(edits => edits.AddAction(Key));

    public void ToggleRecording()
    {
        if (IsRecording)
        {
            StopRecording();
        }
        else if (IsMacro)
        {
            (_recorder, _recordingKey) = (new MacroRecorder(), Key);
            Refresh();
        }
    }

    /// <summary>Keeps what was recorded. The old steps stay when that is nothing.</summary>
    public void StopRecording()
    {
        if (_recorder is not { } recorder)
        {
            return;
        }

        _recorder = null;
        if (IsMacro && Key == _recordingKey && recorder.Steps.Count > 0)
        {
            Change(edits => edits.SetMacro(Key, recorder.Steps, Macro!.IsWhileHeld));
        }

        Refresh();
    }

    public void Record(int scanCode, bool isExtended, bool isDown, TimeSpan time)
    {
        if (_recorder?.Add(scanCode, isExtended, isDown, Edits?.Original.Layout.IsIso == true, time) == true)
        {
            OnPropertyChanged(nameof(MacroSteps));
        }
    }

    protected override void OnRefresh()
    {
        if (!IsMacro || Key != _recordingKey)
        {
            _recorder = null;
        }

        ActionRow.Show(Actions, MultiAction?.Actions ?? [], ChangeAction);
        if (CanEditWithFn)
        {
            string[] standard = Edits!.Model.Fn.BuiltIn(Key) is null ? [ProfileDocument.Nothing] : [BuiltInJob, ProfileDocument.Nothing];
            WithFn.Show([.. standard, .. Keys.SendNames], Edits!.HasFnMacro(Key) ? FnMacro : Edits.WithFn(Key) ?? standard[0]);
        }

        if (!CanEdit)
        {
            return;
        }

        Kind.Show([.. Kinds.Select(kind => kind.Name)], Kinds.First(kind => kind.Kind == CurrentKind).Name);
        Sends.Show([ProfileDocument.Nothing, .. Keys.SendNames, .. Edits!.Model.HasController ? ControllerTargets.Names : []], Edits!.Document.Remap!.TryGet(Keys.Label(Key), out string? sends) ? sends : null);
        Tap.Show(Keys.SendNames, TapHold?.Tap);
        Hold.Show(Keys.SendNames, TapHold?.Hold);
    }

    private static string Lines(IReadOnlyList<string> steps) => string.Join("\r", steps); // a text box ends its lines with only this

    private void ChangeText(string text, Action<ProfileEdits> change)
    {
        _refused = (Edits!.Document, Key, text);
        Change(change);
    }

    private void ChangeAction(int index, (string Key, string When)? action)
    {
        if (MultiAction is { } now)
        {
            (string, string)[] actions = [.. now.Actions];
            Change(edits => edits.SetMultiAction(Key, now with { Actions = [.. actions[..index], .. action is { } changed ? [changed] : ((string, string)[])[], .. actions[(index + 1)..]] }));
        }
    }

    private void ChangeTapHold(Func<TapHoldSettings, TapHoldSettings> change)
    {
        if (TapHold is { } both)
        {
            Change(edits => edits.SetTapHold(Key, change(both)));
        }
    }
}
