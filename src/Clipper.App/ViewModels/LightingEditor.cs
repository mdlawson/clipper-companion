using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

public sealed record NamedColour(string Name, string Colour);

public sealed class LightingEditor : EditorViewModel
{
    private const string KeyColours = "Colour for each key";
    private const string SeveralLayers = "Several layers";
    private static readonly string[] Speeds = ["Slow", "Medium", "Fast"]; // 3, 4, 5
    private static readonly (int Code, string Name)[] Directions = [(4, "Right"), (5, "Left"), (1, "Down"), (2, "Up"), (6, "Clockwise"), (7, "Anticlockwise")];

    public LightingEditor(ProfileViewModel owner)
        : base(owner)
    {
        Kind = new Choice(ChooseKind);
        Speed = new Choice(name => ChangeEffect(speed: Array.IndexOf(Speeds, name) + 3));
        Direction = new Choice(name => ChangeEffect(direction: Directions.First(direction => direction.Name == name).Code));
    }

    public static IReadOnlyList<NamedColour> Palette { get; } =
    [
        new("Red", "#ff0000"), new("Orange", "#ff7000"), new("Yellow", "#ffd000"), new("Green", "#40ff00"), new("Mint", "#00ffb0"),
        new("Light blue", "#00a0ff"), new("Blue", "#0020ff"), new("Purple", "#8000ff"), new("Pink", "#ff00c0"), new("White", "#ffffff"),
    ];

    public Choice Kind { get; }

    public Choice Speed { get; }

    public Choice Direction { get; }

    public IReadOnlyList<ColourSlot> EffectColours { get; private set; } = [];

    public IReadOnlyList<ColourSlot> Indicators { get; private set; } = [];

    public bool IsKeyColours => Edits?.ColourCount is not null;

    public bool IsEffect => Effect is not null;

    public bool HasDirection => Effect?.Directions.Count > 1;

    public bool HasRandom => Effect?.RandomColours is not null;

    public bool HasEffectColours => EffectColours.Count > 0;

    public bool CanPaint => Selected.Count > 0;

    public string PaintHelp => Selected.Count switch
    {
        0 => "Select keys, then choose their colour. Ctrl+A selects all.",
        1 => "Choose a colour for the selected key.",
        _ => $"Choose a colour for the {Selected.Count} selected keys.",
    };

    public string CountText => $"{Edits?.ColourCount ?? 0} of {LightingLimits.MaxLayers} colours used";

    public string Problem => Edits?.LightingProblem ?? "";

    /// <summary>The colour offered first in the picker.</summary>
    public string LastColour { get; private set; } = "#ff2800";

    public bool? IsRandom
    {
        get => Layer is { } layer && AnimatedEffect.IsRandom(layer);
        set => ChangeEffect(isRandom: value == true);
    }

    private AnimatedEffect? Effect => AnimatedEffect.Of(Edits?.Document.Lighting);

    private LayerSettings? Layer => Effect is null ? null : Edits!.Document.Lighting!.Layers![0];

    /// <param name="colour">Null for no light.</param>
    public void Paint(string? colour)
    {
        LastColour = colour ?? LastColour;
        Change(edits => edits.SetColour(Selected, colour));
    }

    public void SetEffectColour(ColourSlot slot, string colour) =>
        ChangeEffect(colours: [.. EffectColours.Select(other => other == slot ? colour : other.Colour)]);

    public void SetIndicator(ColourSlot slot, string colour) => Change(edits => edits.SetIndicator(slot.Id, colour));

    protected override void OnRefresh()
    {
        ProfileDocument? document = Edits?.Document;
        string[] kinds = [KeyColours, .. AnimatedEffect.All.Select(effect => Capital(effect.Name))];
        Kind.Show(kinds, document?.Lighting is null ? null : IsKeyColours ? KeyColours : Effect is { } effect ? Capital(effect.Name) : SeveralLayers);
        Speed.Show(Speeds, Layer?.Speed is >= 3 and <= 5 and var speed ? Speeds[speed - 3] : null);
        Direction.Show([.. Directions.Where(d => Effect?.Directions.Contains(d.Code) == true).Select(d => d.Name)], Directions.FirstOrDefault(d => d.Code == Layer?.Direction).Name);
        EffectColours = ColourSlot.Update(EffectColours, [.. (Layer?.Colours ?? []).Select((colour, i) =>
            ($"Effect{i + 1}", Effect!.Name == "watercolour" && i == 0 ? "Background" : $"Colour {i + 1}", colour))]);
        Indicators = ColourSlot.Update(Indicators, [.. (document?.Indicators ?? []).Select(light => (light.Key, ProfileDescriptions.IndicatorName(light.Key), light.Value))]);
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private void ChooseKind(string kind)
    {
        if (kind == KeyColours)
        {
            Change(edits => edits.UseKeyColours(LastColour));
        }
        else if (AnimatedEffect.All.FirstOrDefault(effect => Capital(effect.Name) == kind) is { } effect)
        {
            Change(edits => edits.SetEffect(effect, Layer?.Speed ?? 4, Layer?.Direction ?? 0));
        }
    }

    private void ChangeEffect(int? speed = null, int? direction = null, bool? isRandom = null, IReadOnlyList<string>? colours = null)
    {
        if (Effect is { } effect && Layer is { } layer)
        {
            Change(edits => edits.SetEffect(effect, speed ?? layer.Speed, direction ?? layer.Direction, isRandom ?? AnimatedEffect.IsRandom(layer), colours ?? layer.Colours));
        }
    }
}
