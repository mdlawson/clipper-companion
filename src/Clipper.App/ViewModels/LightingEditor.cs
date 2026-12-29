using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

public sealed record NamedColour(string Name, string Colour);

public sealed class LightingEditor : EditorViewModel
{
    private const string KeyColours = "Colour for each key";
    private const string NoEffect = "No effect";
    private const string SeveralLayers = "Several layers";
    private static readonly string[] Speeds = ["Slow", "Medium", "Fast"]; // 3, 4, 5
    private static readonly (int Code, string Name)[] Directions = [(4, "Right"), (5, "Left"), (1, "Down"), (2, "Up"), (6, "Clockwise"), (7, "Anticlockwise")];

    public LightingEditor(ProfileViewModel owner)
        : base(owner)
    {
        Kind = new Choice(ChooseKind);
        KeyEffect = new Choice(ChooseKeyEffect);
        Speed = new Choice(name => ChangeEffect(speed: Array.IndexOf(Speeds, name) + 3));
        Direction = new Choice(name => ChangeEffect(direction: Directions.First(direction => direction.Name == name).Code));
    }

    public static IReadOnlyList<NamedColour> Palette { get; } =
    [
        new("Red", "#ff0000"), new("Orange", "#ff7000"), new("Yellow", "#ffd000"), new("Green", "#40ff00"), new("Mint", "#00ffb0"),
        new("Light blue", "#00a0ff"), new("Blue", "#0020ff"), new("Purple", "#8000ff"), new("Pink", "#ff00c0"), new("White", "#ffffff"),
    ];

    public Choice Kind { get; }

    /// <summary>The effect of the selected keys. The other keys keep theirs.</summary>
    public Choice KeyEffect { get; }

    public Choice Speed { get; }

    public Choice Direction { get; }

    public IReadOnlyList<ColourSlot> EffectColours { get; private set; } = [];

    public IReadOnlyList<ColourSlot> Indicators { get; private set; } = [];

    /// <summary>False for lighting that this app can't edit key by key.</summary>
    public bool IsEditable => Edits?.Lights is not null;

    public bool IsEffect => Layer is not null;

    public string EffectTitle => $"{(Layer is { } layer ? Capital(layer.Effect) : "")} on {(Whole is not null ? "all keys" : Selected.Count == 1 ? "the selected key" : $"the {Selected.Count} selected keys")}";

    public bool HasDirection => Effect?.Directions.Count > 1;

    public bool HasRandom => Effect?.RandomColours is not null;

    public bool HasEffectColours => EffectColours.Count > 0;

    public bool CanPaint => Selected.Count > 0;

    public string PaintHelp => Selected.Count switch
    {
        0 => "Select keys, then choose their colour or effect. Ctrl+A selects all.",
        1 => "Choose a colour or an effect for the selected key.",
        _ => $"Choose a colour or an effect for the {Selected.Count} selected keys.",
    };

    /// <summary>Each colour takes one of the keyboard's layers, and so does each effect.</summary>
    public string CountText
    {
        get
        {
            (int all, int effects) = Edits?.Lights is { } lights ? (lights.Count, lights.EffectCount) : (0, 0);
            return effects == 0
                ? $"{all} of {LightingLimits.MaxLayers} colours used"
                : $"{all} of {LightingLimits.MaxLayers} colours and effects used";
        }
    }

    public string Problem => Edits?.LightingProblem ?? "";

    /// <summary>The colour offered first in the picker.</summary>
    public string LastColour { get; private set; } = "#ff2800";

    public bool? IsRandom
    {
        get => Layer is { } layer && AnimatedEffect.IsRandom(layer);
        set => ChangeEffect(isRandom: value == true);
    }

    /// <summary>The effect on all keys, or null when there isn't just one.</summary>
    private AnimatedEffect? Whole => AnimatedEffect.Of(Edits?.Document.Lighting);

    /// <summary>What the controls of the effect change: the one on all keys, or else the one that all selected keys share.</summary>
    private LayerSettings? Layer { get; set; }

    private AnimatedEffect? Effect => Layer is null ? null : AnimatedEffect.Named(Layer.Effect);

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
        KeyLights? lights = Edits?.Lights;
        LayerSettings?[] looks = lights is null ? [] : [.. Selected.Select(key => lights.Look(Keys.Label(key)))];
        LayerSettings? shared = looks.Length > 0 && looks.All(look => KeyLights.IsSame(look, looks[0])) ? looks[0] : null;
        Layer = Whole is not null ? document!.Lighting!.Layers![0] : shared is not null && !KeyLights.IsStill(shared) ? shared : null;
        string[] names = [.. looks.Select(look => look is null || KeyLights.IsStill(look) ? NoEffect : Capital(look.Effect)).Distinct().Take(2)];
        KeyEffect.Show([NoEffect, .. AnimatedEffect.All.Select(effect => Capital(effect.Name))], names is [var name] ? name : null);
        string[] kinds = [KeyColours, .. AnimatedEffect.All.Select(effect => Capital(effect.Name))];
        Kind.Show(kinds, document?.Lighting is null ? null : Whole is { } whole ? Capital(whole.Name) : lights is not null ? KeyColours : SeveralLayers);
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

    private void ChooseKeyEffect(string name)
    {
        if (name == NoEffect)
        {
            Paint(LastColour);
        }
        else if (AnimatedEffect.All.FirstOrDefault(effect => Capital(effect.Name) == name) is { } effect)
        {
            Change(edits => edits.SetKeyEffect(Selected, effect, Layer?.Speed ?? 4, Layer?.Direction ?? 0));
        }
    }

    private void ChangeEffect(int? speed = null, int? direction = null, bool? isRandom = null, IReadOnlyList<string>? colours = null)
    {
        if (Effect is { } effect && Layer is { } layer)
        {
            IEnumerable<byte> keys = Whole is null ? Selected : Keys.OnBoard(Edits!.Original.IsIso);
            Change(edits => edits.SetKeyEffect(keys, effect, speed ?? layer.Speed, direction ?? layer.Direction, isRandom ?? AnimatedEffect.IsRandom(layer), colours ?? layer.Colours));
        }
    }
}
