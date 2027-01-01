using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

public sealed class PressEditor : EditorViewModel
{
    private static readonly (string Code, string Name)[] Modes = [("last", "The last key wins"), ("first", "The first key wins"), ("neutral", "Neither is sent")];

    public PressEditor(ProfileViewModel owner)
        : base(owner)
    {
        FirstKey = new Choice(key => ChangeFlashTap(tap => key == tap.SecondKey ? tap with { FirstKey = key, SecondKey = tap.FirstKey } : tap with { FirstKey = key }));
        SecondKey = new Choice(key => ChangeFlashTap(tap => key == tap.FirstKey ? tap with { SecondKey = key, FirstKey = tap.SecondKey } : tap with { SecondKey = key }));
        Mode = new Choice(name => ChangeFlashTap(tap => tap with { Mode = Modes.First(mode => mode.Name == name).Code }));
    }

    public Choice FirstKey { get; }

    public Choice SecondKey { get; }

    public Choice Mode { get; }

    public bool CanSetDistance => Measured.Length > 0 && Edits?.Document.Press is not null;

    public string Help => Edits is null ? "This profile can only be looked at." : Selected.Count switch
    {
        0 => "Select keys to change them. Ctrl+A selects all.",
        > 0 when Measured.Length == 0 => "This key only switches, so it has no press distance.",
        1 => "Changes apply to the selected key.",
        _ => $"Changes apply to the {Selected.Count} selected keys.",
    };

    /// <summary>NaN, which shows as empty, when the selected keys differ.</summary>
    public double Distance
    {
        get => CanSetDistance ? Common(Names.Select(key => Edits!.Document.Press!.Of(key) ?? double.NaN)) ?? double.NaN : double.NaN;
        set => ChangeNumber(value, Distance, edits => edits.SetPress(Selected, value));
    }

    public string DistanceHint => CanSetDistance && double.IsNaN(Distance) ? "Mixed" : "";

    public bool CanSetRapidTrigger => Measured.Length > 0 && Edits?.Document.RapidTrigger is not null;

    /// <summary>Null when only some of the selected keys have it.</summary>
    public bool? HasRapidTrigger => Rapid.Length == 0 ? false : Rapid.Length == Measured.Length ? true : null;

    public bool CanTuneRapidTrigger => Rapid.Length > 0;

    public double RapidPress
    {
        get => Common(Rapid.Select(rapid => rapid.Press)) ?? double.NaN;
        set => ChangeNumber(value, RapidPress, edits => edits.SetRapidTrigger(Selected, press: value));
    }

    public double RapidRelease
    {
        get => Common(Rapid.Select(rapid => rapid.Release)) ?? double.NaN;
        set => ChangeNumber(value, RapidRelease, edits => edits.SetRapidTrigger(Selected, release: value));
    }

    public bool? IsContinuous => Rapid.All(rapid => !rapid.IsContinuous) ? false : Rapid.All(rapid => rapid.IsContinuous) ? true : null;

    public bool HasFlashTap => FlashTap is not null;

    public bool IsFlashTapOn
    {
        get => FlashTap?.IsOn == true;
        set
        {
            if (value != IsFlashTapOn)
            {
                ChangeFlashTap(tap => tap with { IsOn = value });
            }
        }
    }

    public string FlashTapColour => FlashTap?.Colour ?? "#000000";

    private FlashTapSettings? FlashTap => Edits?.Document.FlashTap;

    /// <summary>The selected keys that measure how far they are pressed. Some only switch.</summary>
    private byte[] Measured => Edits is null ? [] : [.. Selected.Where(key => !Edits.Model.KeysWithoutDistance.Contains(key))];

    private IEnumerable<string> Names => Measured.Select(Keys.Label);

    private RapidTriggerSettings[] Rapid => Edits?.Document.RapidTrigger is { } all
        ? [.. Names.Select(key => all.TryGet(key, out RapidTriggerSettings? rapid) ? rapid : null).OfType<RapidTriggerSettings>()]
        : [];

    /// <summary>Turns it on for all selected keys, unless all have it already.</summary>
    public void ToggleRapidTrigger()
    {
        bool isOn = HasRapidTrigger != true;
        Change(edits => edits.SetRapidTrigger(Selected, isOn));
    }

    public void ToggleContinuous()
    {
        bool isOn = IsContinuous != true;
        Change(edits => edits.SetRapidTrigger(Selected, isContinuous: isOn));
    }

    public void SetFlashTapColour(string colour) => ChangeFlashTap(tap => tap with { Colour = colour });

    protected override void OnRefresh()
    {
        string[] keys = Edits is null ? [] : [.. Edits.Original.Layout.Keys.Where(key => !Edits.Model.KeysWithoutFlashTap.Contains(key)).Order().Select(Keys.Label)];
        FirstKey.Show(keys, FlashTap?.FirstKey);
        SecondKey.Show(keys, FlashTap?.SecondKey);
        Mode.Show([.. Modes.Select(mode => mode.Name)], Modes.FirstOrDefault(mode => mode.Code == FlashTap?.Mode).Name);
    }

    private void ChangeFlashTap(Func<FlashTapSettings, FlashTapSettings> change)
    {
        if (FlashTap is { } tap)
        {
            Change(edits => edits.SetFlashTap(change(tap)));
        }
    }
}
