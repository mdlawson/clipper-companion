namespace Clipper.Formats;

/// <summary>The settings of the whole keyboard that matter for showing its profiles.</summary>
/// <param name="ActiveProfile">Position in the profile list, counted from 0.</param>
/// <param name="IsIso">Null when the keyboard doesn't say.</param>
public sealed record KeyboardSettings(int? ActiveProfile, bool? IsIso)
{
    public const ushort LayoutProperty = 0x0041;
    public const ushort ActiveProfileProperty = 0x006e;
    private const byte IsoLayout = 2;

    /// <summary>The layout that names the keys. ISO when the keyboard doesn't say.</summary>
    public KeyLayout LayoutOf(KeyboardModel model) => model.Layout(IsIso ?? true);

    public static KeyboardSettings Read(IReadOnlyDictionary<ushort, byte[]> properties) => new(
        properties.GetValueOrDefault(ActiveProfileProperty) is [byte active, ..] ? active : null,
        properties.GetValueOrDefault(LayoutProperty) is [byte layout, ..] ? layout == IsoLayout : null);
}
