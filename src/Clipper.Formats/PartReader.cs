using static Clipper.Formats.ProfileReader;

namespace Clipper.Formats;

/// <summary>Reads single files whose first two bytes were already checked. Returns null when the file is damaged.</summary>
internal static class PartReader
{
    public static Effect? Effect(byte[] data)
    {
        const int ColourStart = 7;
        if (data.Length <= ColourStart)
        {
            return null;
        }

        int colourCount = data[6];
        int keyCountAt = ColourStart + (4 * colourCount);
        if (keyCountAt >= data.Length || keyCountAt + 1 + data[keyCountAt] > data.Length)
        {
            return null;
        }

        Rgba[] colours = new Rgba[colourCount];
        for (int i = 0; i < colourCount; i++)
        {
            ReadOnlySpan<byte> colour = data.AsSpan(ColourStart + (4 * i), 4); // opacity, blue, green, red
            colours[i] = new Rgba(colour[3], colour[2], colour[1], colour[0]);
        }

        // Bytes after the last key are left over from an earlier, longer list.
        byte[] keys = data.AsSpan(keyCountAt + 1, data[keyCountAt]).ToArray();
        return new Effect((ushort)((data[0] << 8) | data[1]), data[2], data[3], data[4], colours, keys);
    }

    public static Distances? Distances(byte[] data)
    {
        if (data.Length < 3 || data.Length != 3 + (3 * data[2]))
        {
            return null;
        }

        var keys = new Dictionary<byte, Distance>();
        for (int i = 3; i < data.Length; i += 3)
        {
            keys[data[i]] = new Distance(data[i + 1] == 1, data[i + 2] / 10.0);
        }

        return new Distances(keys);
    }

    public static RapidTriggers? RapidTriggers(byte[] data)
    {
        if (data.Length < 3 || data.Length != 3 + (5 * data[2]))
        {
            return null;
        }

        var keys = new Dictionary<byte, RapidTrigger>();
        for (int i = 3; i < data.Length; i += 5)
        {
            byte flags = data[i + 1];
            keys[data[i]] = new RapidTrigger((flags & 1) != 0, (flags & 2) != 0, data[i + 2] / 10.0, data[i + 3] / 10.0, data[i + 4] / 10.0);
        }

        return new RapidTriggers(keys);
    }

    public static ProfileProperties? Properties(byte[] data)
    {
        if (data.Length < 4 || data.Length != 4 + (6 * U16(data, 2)))
        {
            return null;
        }

        var values = new Dictionary<ushort, byte[]>();
        for (int i = 4; i < data.Length; i += 6)
        {
            values.TryAdd(U16(data, i), data[(i + 2)..(i + 6)]);
        }

        return new ProfileProperties(values);
    }

    /// <summary>One byte per key code from position 2. Zero means the keyboard has no such key.</summary>
    public static KeySwitches? KeySwitches(byte[] data)
    {
        var keys = new Dictionary<byte, byte>();
        for (int code = 0; code <= byte.MaxValue && 2 + code < data.Length; code++)
        {
            if (data[2 + code] != 0)
            {
                keys[(byte)code] = data[2 + code];
            }
        }

        return keys.Count == 0 ? null : new KeySwitches(keys);
    }
}
