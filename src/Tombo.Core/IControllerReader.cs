namespace Tombo.Core;

/// <summary>Reads what the keyboard sends while it is a game controller. Reading it sends nothing to the keyboard.</summary>
public interface IControllerReader
{
    /// <summary>
    /// Both triggers, then the two directions of each stick, in the order of <see cref="Formats.ControllerTargets.Independent"/>. From 0 to 1.
    /// Null when there is no such controller.
    /// </summary>
    IReadOnlyList<double>? Read();
}
