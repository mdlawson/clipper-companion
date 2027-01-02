namespace Tombo.Formats;

/// <summary>The parts of a controller that a key can be, while the keyboard is also a controller. Buttons are only on or off. The others follow how far the key is pressed.</summary>
public static class ControllerTargets
{
    public const int FirstTrigger = 8, FirstStick = 16, Guide = 24;

    /// <summary>In the order of the keyboard's numbers, which start at 0. The letters are where an Xbox controller has them.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "Controller A", "Controller B", "Controller X", "Controller Y", "Controller Back", "Controller Start", "Left bumper", "Right bumper",
        "Left trigger", "Right trigger", "D-pad left", "D-pad right", "D-pad up", "D-pad down", "Left stick click", "Right stick click",
        "Left stick left", "Left stick right", "Left stick up", "Left stick down", "Right stick left", "Right stick right", "Right stick up", "Right stick down",
        "Controller Guide",
    ];

    /// <summary>The ones that don't share anything with another, for watching keys: two triggers and one direction of each stick axis.</summary>
    public static IReadOnlyList<string> Independent { get; } = [.. ((int[])[8, 9, 17, 18, 21, 22]).Select(number => Names[number])];

    public static bool IsTarget(string name) => NumberOf(name) is not null;

    /// <summary>Whether it follows how far the key is pressed.</summary>
    public static bool IsAnalog(string name) => NumberOf(name) is FirstTrigger or FirstTrigger + 1 or (>= FirstStick and < Guide);

    internal static int? NumberOf(string name) => Names.Index().Where(entry => Keys.IsSame(entry.Item, name)).Select(entry => (int?)entry.Index).FirstOrDefault();
}
