namespace Clipper.Formats;

/// <param name="Code">The keyboard's code for the key, or 0 for a gap.</param>
/// <param name="Width">In units of one letter key.</param>
/// <param name="Height">In rows. A tall key reaches into the row below.</param>
public readonly record struct BoardKey(byte Code, double Width, double Height = 1);

/// <summary>Which keys one layout of a model has, and where they are.</summary>
public sealed class KeyLayout
{
    private const byte RightAlt = 111;
    private readonly HashSet<byte> _keys;

    internal KeyLayout(KeyboardModel model, bool isIso, IReadOnlyList<IReadOnlyList<BoardKey>> rows)
    {
        (Model, IsIso, Rows) = (model, isIso, rows);
        InFileOrder = FileOrder(rows);
        _keys = [.. InFileOrder];
    }

    public KeyboardModel Model { get; }

    public bool IsIso { get; }

    /// <summary>The keys as they are on the keyboard, for drawing them.</summary>
    public IReadOnlyList<IReadOnlyList<BoardKey>> Rows { get; }

    public IReadOnlySet<byte> Keys => _keys;

    /// <summary>
    /// The order that profile files list keys in, with Fn before the right Alt key as in every earlier version. This
    /// must not follow <see cref="Rows"/>: the same profile has to give the same file.
    /// </summary>
    public IReadOnlyList<byte> InFileOrder { get; }

    /// <summary>These keys in the order that profile files list them in, wherever they are drawn.</summary>
    public IEnumerable<byte> SortForFile(IReadOnlyCollection<byte> codes) => InFileOrder.Where(codes.Contains);

    /// <summary>The key with this label, or null. Ignores case and outer spaces.</summary>
    public byte? CodeOf(string label) =>
        _keys.Order().Where(code => Formats.Keys.IsSame(Formats.Keys.Label(code), label)).Select(code => (byte?)code).FirstOrDefault();

    private static List<byte> FileOrder(IReadOnlyList<IReadOnlyList<BoardKey>> rows)
    {
        List<byte> codes = [.. rows.SelectMany(row => row).Select(key => key.Code).Where(code => code != 0)];
        int fn = codes.IndexOf(Formats.Keys.Fn), rightAlt = codes.IndexOf(RightAlt);
        if (fn < rightAlt)
        {
            (codes[fn], codes[rightAlt]) = (RightAlt, Formats.Keys.Fn);
        }

        return codes;
    }
}
