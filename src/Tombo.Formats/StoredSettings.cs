using System.Buffers.Binary;

namespace Tombo.Formats;

/// <summary>The settings outside the profiles, as they were read. What isn't fully understood is null, and can't be changed.</summary>
/// <param name="Values">The raw values behind <paramref name="Board"/> and <paramref name="Game"/>.</param>
/// <param name="GameFile">File 72, the press distances of Game Mode, or null.</param>
public sealed record StoredSettings(
    BoardSettings? Board, GameMode? Game, bool IsGameModeOn, KeyLayout Layout, IReadOnlyDictionary<ushort, byte[]> Values, byte[]? GameFile)
{
    public const ushort GameFileId = 72;
    internal const int MinGameFileLength = 14;
    private const ushort GameModeOn = 225;

    internal static readonly int[] Rates = [125, 250, 500, 1000, 2000, 4000, 8000];
    internal static readonly string[] FlashTapModes = ["neutral", "last", "first"];

    /// <summary>The polling rates the keyboard has, in Hz.</summary>
    public static IReadOnlyList<int> PollingRates => Rates;

    /// <summary>Of every model together.</summary>
    public static IReadOnlyList<ushort> BoardProperties { get; } =
    [
        BoardProperty.PollingRate, BoardProperty.Brightness, BoardProperty.WinLock,
        BoardProperty.WinLockLight, BoardProperty.CapsLockLight, BoardProperty.ScrollLockLight, BoardProperty.RapidTriggerLight,
    ];

    /// <summary>What matters here of one model: also whether it is a controller, when it can be one.</summary>
    public static IReadOnlyList<ushort> PropertiesOf(KeyboardModel model) => [.. BoardProperties, .. model.HasController ? [BoardProperty.Controller] : (ushort[])[], .. GameProperties];

    public static IReadOnlyList<ushort> GameProperties { get; } =
        [GameModeOn, 227, 228, 229, 234, 235, 236, 238, 239, 250, 256, 257, 258, 259, 260];

    public static StoredSettings Read(IReadOnlyDictionary<ushort, byte[]> properties, IReadOnlyDictionary<ushort, byte[]> files, KeyboardModel model)
    {
        KeyLayout layout = KeyboardSettings.Read(properties).LayoutOf(model);
        Dictionary<ushort, byte[]> values = PropertiesOf(model)
            .Where(id => properties.GetValueOrDefault(id) is { Length: 4 }).ToDictionary(id => id, id => properties[id]);
        byte[]? file = files.GetValueOrDefault(GameFileId);
        ushort[] needed = [BoardProperty.PollingRate, BoardProperty.Brightness, BoardProperty.WinLock, .. model.IndicatorSwitches];
        int Number(ushort id) => BinaryPrimitives.ReadUInt16LittleEndian(values[id]);
        bool? Light(ushort id) => model.IndicatorSwitches.Contains(id) ? Number(id) != 0 : null;

        BoardSettings? board = !needed.All(values.ContainsKey) ? null : new BoardSettings(
            Percent(Number(BoardProperty.Brightness)),
            RateOf(Number(BoardProperty.PollingRate)),
            Number(BoardProperty.WinLock) == 1,
            new IndicatorLights(Light(BoardProperty.WinLockLight), Light(BoardProperty.CapsLockLight), Light(BoardProperty.ScrollLockLight), Light(BoardProperty.RapidTriggerLight)),
            values.ContainsKey(BoardProperty.Controller) ? ControllerMode.Of(Number(BoardProperty.Controller)) : null);

        GameMode? game = !GameProperties.All(values.ContainsKey) ? null : new GameMode(
            new GameLight(Number(227) == 1, Colour(values[228]), Percent(Number(234))),
            Number(235) == 1,
            Number(238) == 1,
            RateOf(Number(229)) is { } rate ? new GameRate(Number(239) == 1, rate) : null,
            file is not [0x63, 0, ..] || file.Length < MinGameFileLength ? null : new GamePress(
                Number(250) == 1,
                file[3] / 10.0,
                new GameRapidTrigger(Number(236) == 1 && (file[10] & 1) != 0, file[12] / 10.0, file[13] / 10.0, (file[10] & 2) != 0)),
            Number(257) < FlashTapModes.Length && layout.Keys is var keys && keys.Contains(values[259][0]) && keys.Contains(values[260][0])
                ? new GameFlashTap(Number(256) == 1, [Keys.Label(values[259][0]), Keys.Label(values[260][0])], FlashTapModes[Number(257)], Colour(values[258]))
                : null);
        return new StoredSettings(board, game, values.TryGetValue(GameModeOn, out byte[]? on) && on is [1, 0, ..], layout, values, file);
    }

    /// <summary>True when the keyboard holds exactly the same, also in what this app doesn't show.</summary>
    public bool HasSameContents(StoredSettings other) =>
        Values.Count == other.Values.Count && Values.All(entry => other.Values.GetValueOrDefault(entry.Key)?.SequenceEqual(entry.Value) == true)
        && (GameFile is null ? other.GameFile is null : other.GameFile is not null && GameFile.SequenceEqual(other.GameFile));

    private static int Percent(int thousandths) => (int)Math.Floor((thousandths / 10.0) + 0.5);

    private static int? RateOf(int value) => value >= 1 && value <= Rates.Length ? Rates[value - 1] : null;

    private static string Colour(byte[] value) => new Rgba(value[2], value[1], value[0], 255).ToHex();
}

internal static class BoardProperty
{
    public const ushort PollingRate = 1;
    public const ushort Brightness = 2;
    public const ushort WinLock = 69;

    public const ushort WinLockLight = 99;
    public const ushort CapsLockLight = 155;
    public const ushort ScrollLockLight = 156;
    public const ushort RapidTriggerLight = 278;

    public const ushort Controller = 282;
}
