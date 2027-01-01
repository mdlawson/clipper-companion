namespace Clipper.Formats;

public static class LightingLimits
{
    /// <summary>
    /// The most lighting layers a profile may have, still or animated. The firmware has six slots but clears only five when it loads a
    /// profile, so the first of six layers keeps running on memory that is used for something else, and can crash the keyboard later.
    /// </summary>
    public const int MaxLayers = 5;

    /// <summary>The most layers a stored profile can have and still be edited. Corsair's software and earlier versions allowed six.</summary>
    public const int MaxReadableLayers = 6;

    private static readonly (int Flags, int Colours)[] NoColours = [], OneToThree = [(3, 1), (1, 3)], TwoOrRandom = [(1, 2), (2, 0)];

    // What the firmware accepts. It silently leaves out a layer with anything else.
    private static readonly Dictionary<string, (int[] Directions, (int Flags, int Colours)[] Modes)> Accepted = new()
    {
        ["horizon"] = ([1, 2, 4, 5], NoColours), ["rainbow wave"] = ([1, 2, 4, 5], NoColours), ["spiral rainbow"] = ([6, 7], NoColours),
        ["watercolour"] = ([0], OneToThree), ["colour wave"] = ([1, 2, 4, 5], TwoOrRandom), ["visor"] = ([0, 4], TwoOrRandom),
        ["rain"] = ([0, 1], TwoOrRandom), ["type ripple"] = ([0], TwoOrRandom), ["type gradient"] = ([0], TwoOrRandom),
        ["colour shift"] = ([0], TwoOrRandom), ["colour pulse"] = ([0], TwoOrRandom),
    };

    /// <summary>Why the keyboard would leave out this layer, or null when it shows it.</summary>
    /// <param name="keys">Key codes.</param>
    public static string? LayerProblem(string effect, int flags, int speed, int direction, int colours, IReadOnlyList<byte> keys, KeyboardModel model)
    {
        if (effect == "static")
        {
            return (flags, speed, direction) != (1, 0, 0) || colours == 0 ? "A still colour can't have a speed or direction, and needs a colour."
                : keys.Count == 0 || keys.Any(key => key == 0 || key > model.LastLitKey) ? "A still colour has a key without a light." : null;
        }

        if (!Accepted.TryGetValue(effect, out (int[] Directions, (int Flags, int Colours)[] Modes) accepted))
        {
            return $"This keyboard can't show the effect \"{effect}\".";
        }

        return speed is < 3 or > 5 ? $"The speed of {effect} is not one the keyboard can show."
            : !accepted.Directions.Contains(direction) ? $"The direction of {effect} is not one the keyboard can show."
            : accepted.Modes.Length == 0 ? colours == 0 ? null : $"The effect {effect} can't have colours of its own."
            : accepted.Modes.Contains((flags, colours)) ? null : $"The effect {effect} has the wrong number of colours.";
    }

    /// <summary>Whether loading this profile can make the keyboard freeze later.</summary>
    public static bool HasTooManyLayers(Profile? profile) => profile?.Lighting.Value?.Layers.Count > MaxLayers;

    /// <summary>Whether a layer's file holds colours of its own. False for a file that can't be read.</summary>
    public static bool HasColours(byte[]? layer) => layer is not null && PartReader.Effect(layer)?.Colours.Count > 0;

    /// <summary>Whether the keyboard shows a stored layer. False for a file that can't be read.</summary>
    public static bool IsShown(byte[]? layer, KeyboardModel model) => layer is not null && PartReader.Effect(layer) is { } effect
        && LayerProblem(effect.Name, effect.Flags, effect.Speed, effect.Direction, effect.Colours.Count, effect.Keys, model) is null;

    /// <summary>Why another profile can't be saved now: the end of every save makes the keyboard load the profile in use.</summary>
    public static string ProfileInUseProblem { get; } =
        $"The profile in use has more than {MaxLayers} lighting layers, which can freeze the keyboard. Save that profile with {MaxLayers} or fewer first.";
}

/// <summary>An animated effect Corsair offers for this keyboard.</summary>
/// <param name="Directions">Codes, the usual one first. Empty when the effect has no direction.</param>
/// <param name="RandomColours">How many colours remain to choose with random colours on, or null when it can't use them.</param>
public sealed record AnimatedEffect(string Name, IReadOnlyList<int> Directions, int Colours, int? RandomColours)
{
    private static readonly string[] UsualColours = ["#ff2600", "#3c4bff", "#ffffff"];

    public static IReadOnlyList<AnimatedEffect> All { get; } =
    [
        new("rainbow wave", [4, 5, 1, 2], 0, null), new("spiral rainbow", [6, 7], 0, null), new("horizon", [4, 5, 1, 2], 0, null),
        new("watercolour", [], 3, 1), new("colour shift", [], 2, 0), new("colour pulse", [], 2, 0), new("colour wave", [4, 5, 1, 2], 2, 0),
        new("visor", [4], 2, 0), new("type gradient", [], 2, 0), new("type ripple", [], 2, 0),
    ];

    public static AnimatedEffect? Named(string name) => All.FirstOrDefault(effect => effect.Name == name);

    /// <summary>The effect when it is the whole lighting of a profile and can be edited as such, or null.</summary>
    public static AnimatedEffect? Of(LightingSettings? lighting) =>
        lighting?.Layers is [{ Keys: null } only] ? Named(only.Effect) : null;

    /// <summary>Whether a layer uses random colours.</summary>
    public static bool IsRandom(LayerSettings layer) => (layer.Flags & 2) != 0;

    /// <summary>The effect on every key. Unsuitable settings fall back to the usual ones.</summary>
    public LayerSettings With(int speed = 4, int direction = 0, bool isRandom = false, IReadOnlyList<string>? colours = null)
    {
        colours ??= UsualColours;
        isRandom = isRandom && RandomColours is not null;
        int flags = Colours == 0 ? 0 : !isRandom ? 1 : RandomColours > 0 ? 3 : 2;
        string[] used = isRandom
            ? [.. colours.Take(RandomColours!.Value)]
            : [.. Enumerable.Range(0, Colours).Select(i => i < colours.Count ? colours[i] : UsualColours[i])];
        return new LayerSettings(Name, flags, speed, Directions.Contains(direction) ? direction : Directions.FirstOrDefault(), used, null);
    }
}
