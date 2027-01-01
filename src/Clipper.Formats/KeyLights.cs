namespace Clipper.Formats;

/// <summary>
/// Lighting as one look for each key: a still colour, an animated effect, or none. Keys that look the same share one layer, so no two
/// layers have the same key. Where stored layers do, the first one in the list is what the keyboard shows.
/// </summary>
public sealed class KeyLights
{
    private const string Still = "static";
    private readonly KeyMap<LayerSettings> _looks = [];

    /// <summary>How many different looks there are, which is how many layers they need.</summary>
    public int Count => _looks.Select(key => IdOf(key.Value)).Distinct().Count();

    public int EffectCount => _looks.Where(key => key.Value.Effect != Still).Select(key => IdOf(key.Value)).Distinct().Count();

    public bool IsEmpty => _looks.Count == 0;

    /// <summary>The keys that have a light.</summary>
    public IEnumerable<string> Keys => _looks.Names;

    /// <summary>Null when a layer is one that this app can't edit, such as one that is partly transparent.</summary>
    public static KeyLights? Of(LightingSettings? lighting, KeyLayout layout)
    {
        var lights = new KeyLights();
        foreach ((string key, string colour) in lighting?.Keys ?? [])
        {
            lights.SetColour(key, colour);
        }

        foreach (LayerSettings layer in lighting?.Layers ?? [])
        {
            bool isStill = layer.Effect is Still or "solid" && layer.Colours is [{ Length: 7 }];
            if (!isStill && (AnimatedEffect.Named(layer.Effect) is null || layer.Colours.Any(colour => colour.Length != 7)))
            {
                return null;
            }

            foreach (string key in (layer.Keys ?? Board(layout)).Where(key => !lights._looks.Contains(key)))
            {
                lights._looks[key] = isStill ? StillLayer(layer.Colours[0]) : layer with { Keys = null };
            }
        }

        return lighting is null ? null : lights;
    }

    /// <summary>The key's still colour or effect, without its keys, or null when it has no light.</summary>
    public LayerSettings? Look(string key) => _looks.TryGet(key, out LayerSettings? look) ? look : null;

    /// <summary>Whether both keys look the same. Null is no light.</summary>
    public static bool IsSame(LayerSettings? one, LayerSettings? other) => IdOf(one) == IdOf(other);

    public static bool IsStill(LayerSettings look) => look.Effect == Still;

    /// <param name="colour">Like "#ff8000", or null for no light.</param>
    public void SetColour(string key, string? colour)
    {
        if (colour is null)
        {
            _looks.Remove(key);
        }
        else
        {
            _looks[key] = StillLayer(colour);
        }
    }

    public void SetEffect(string key, LayerSettings effect) => _looks[key] = effect with { Keys = null };

    public bool LooksLike(KeyLights other) => _looks.Count == other._looks.Count && _looks.All(key => IsSame(key.Value, other.Look(key.Key)));

    /// <summary>One colour for each key when nothing moves, and otherwise layers that share no key.</summary>
    public LightingSettings ToSettings(KeyLayout layout)
    {
        if (EffectCount == 0)
        {
            var colours = new KeyMap<string>();
            foreach ((string key, LayerSettings look) in _looks)
            {
                colours[key] = look.Colours[0];
            }

            return new LightingSettings(colours, null);
        }

        LayerSettings[] layers = [.. _looks.GroupBy(key => IdOf(key.Value)).Select(group => group.First().Value with { Keys = [.. group.Select(key => key.Key)] })];
        return new LightingSettings(null, layers is [var only] && Board(layout).All(_looks.Contains)
            ? [only with { Keys = null }]
            : [.. layers.Where(layer => !IsStill(layer)), .. layers.Where(IsStill)]);
    }

    internal static string IdOf(LayerSettings? look) =>
        look is null ? "" : $"{look.Effect} {look.Flags} {look.Speed} {look.Direction} {string.Join(" ", look.Colours).ToLowerInvariant()}";

    private static LayerSettings StillLayer(string colour) => new(Still, 1, 0, 0, [colour.ToLowerInvariant()], null);

    private static string[] Board(KeyLayout layout) => [.. layout.Keys.Order().Select(Formats.Keys.Label)];
}
