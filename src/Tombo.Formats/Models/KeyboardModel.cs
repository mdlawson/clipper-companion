using System.Globalization;

namespace Tombo.Formats;

/// <summary>
/// One kind of keyboard: everything that differs between them. The limits come from the firmware named in <see cref="Firmware"/>, and
/// hold for that version only.
/// </summary>
public sealed class KeyboardModel
{
    public const int VendorId = 0x1b1c;

    internal KeyboardModel(Func<bool, IReadOnlyList<IReadOnlyList<BoardKey>>> rows)
    {
        Iso = new KeyLayout(this, isIso: true, rows(true));
        Ansi = new KeyLayout(this, isIso: false, rows(false));
        Keys = [.. Iso.Keys.Union(Ansi.Keys).Order()];
    }

    public static KeyboardModel Clipper => ClipperProMini60.Model;

    public static KeyboardModel VanguardPro96 => Formats.VanguardPro96.Model;

    /// <summary>Every keyboard the app knows, the one that was tried most first.</summary>
    public static IReadOnlyList<KeyboardModel> All => [Clipper, VanguardPro96];

    public required string Name { get; init; }

    /// <summary>The name for files and the command line, like "clipper-pro-mini-60".</summary>
    public string ShortName => Name.Replace(' ', '-').ToLowerInvariant();

    public required int ProductId { get; init; }

    /// <summary>The number it has instead while it is an Xbox controller, or null.</summary>
    public int? ControllerProductId { get; init; }

    /// <summary>Every number that Windows may show for it.</summary>
    public IReadOnlyList<int> ProductIds => ControllerProductId is { } other ? [ProductId, other] : [ProductId];

    /// <summary>The numbers that Windows usually shows for it, like "1b1c:2b31".</summary>
    public string UsbId => string.Create(CultureInfo.InvariantCulture, $"{VendorId:x4}:{ProductId:x4}");

    /// <summary>The only version whose rules were examined. Other versions can be read, but not saved to.</summary>
    public required string Firmware { get; init; }

    /// <summary>False when nobody tried the app on a real one yet, so that everything known comes from its firmware.</summary>
    public bool IsTried { get; init; } = true;

    /// <summary>The length of every USB message, without the report number.</summary>
    public required int MessageLength { get; init; }

    public required int StorageSize { get; init; }

    /// <summary>True when a file that fills its blocks exactly takes one more.</summary>
    public bool UsesBlockForEnd { get; init; }

    public required int MaxNameBytes { get; init; }

    /// <summary>The highest key code that may get an action. The keyboard has a table with room for no more.</summary>
    public required byte LastActionKey { get; init; }

    /// <summary>The highest key code that may be in a layer of lighting.</summary>
    public required byte LastLitKey { get; init; }

    /// <summary>The lights that an effect on all keys names.</summary>
    public required IReadOnlyList<byte> AllLights { get; init; }

    /// <summary>True when it can also be a game controller, and the app knows how it stores that.</summary>
    public bool HasController { get; init; }

    /// <summary>True when the app knows how to ask it how far its keys are pressed.</summary>
    public bool HasReadings { get; init; }

    /// <summary>True when profiles have a file for a dial and one for a screen. The app keeps them as they are.</summary>
    public bool HasDialAndScreen { get; init; }

    /// <summary>The settings that switch an indicator light on or off. Others can't be changed, or don't exist.</summary>
    public required IReadOnlyList<ushort> IndicatorSwitches { get; init; }

    /// <summary>The numbers of the settings that its firmware has.</summary>
    public required IReadOnlyList<ushort> KnownProperties { get; init; }

    /// <summary>Keys that only switch, without press distances or Rapid Trigger.</summary>
    public IReadOnlySet<byte> KeysWithoutDistance { get; init; } = new HashSet<byte>();

    /// <summary>Keys that FlashTap can't use.</summary>
    public IReadOnlySet<byte> KeysWithoutFlashTap { get; init; } = new HashSet<byte> { Formats.Keys.Fn };

    /// <summary>Keys whose own job can't be changed.</summary>
    public IReadOnlySet<byte> KeysWithoutActions { get; init; } = new HashSet<byte> { Formats.Keys.Fn };

    /// <summary>What turns Game Mode on and off.</summary>
    public required string GameModeKeys { get; init; }

    /// <summary>The letters that choose a profile together with Fn, in order, or null when that isn't known.</summary>
    public required string? ProfileKeys { get; init; }

    /// <summary>What its keys do with Fn held.</summary>
    public required FnTable Fn { get; init; }

    public KeyLayout Iso { get; }

    public KeyLayout Ansi { get; }

    /// <summary>The keys of both layouts.</summary>
    public IReadOnlyList<byte> Keys { get; }

    public KeyLayout Layout(bool isIso) => isIso ? Iso : Ansi;

    /// <summary>The model with these USB numbers, or null.</summary>
    public static KeyboardModel? WithUsbId(string? usbId) => All.FirstOrDefault(model => string.Equals(model.UsbId, usbId, StringComparison.OrdinalIgnoreCase));

    public override string ToString() => Name;
}
