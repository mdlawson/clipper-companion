namespace Clipper.Formats;

/// <param name="Caption">Short, for a picture of the key.</param>
/// <param name="Action">What it does, to be used after "to" or "will".</param>
public sealed record BuiltInFunction(string Caption, string Action);

/// <summary>What the keys of one model do with Fn held. The tables are in docs/fn-layer.md.</summary>
/// <param name="functions">The keyboard's own functions.</param>
/// <param name="isFixed">The keys that never get a new action with Fn.</param>
/// <param name="usuallyOff">Standard profiles switch these keys off with Fn, so that isn't worth showing.</param>
public sealed class FnTable(IReadOnlyDictionary<byte, BuiltInFunction> functions, IReadOnlySet<byte> isFixed, IReadOnlySet<byte> usuallyOff)
{
    /// <summary>True for keys that never get a new action with Fn. A profile that already has one keeps it.</summary>
    public bool IsFixed(byte key) => isFixed.Contains(key);

    /// <summary>The keyboard's own function, or null when it has none.</summary>
    public BuiltInFunction? BuiltIn(byte key) => functions.GetValueOrDefault(key);

    internal bool IsUsuallyOff(byte key) => usuallyOff.Contains(key);

    internal static BuiltInFunction Send(string name) => new(name, $"send {name}");
}
