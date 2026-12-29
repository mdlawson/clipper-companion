namespace Clipper.Formats;

public enum FnState
{
    /// <summary>The keyboard's own function.</summary>
    BuiltIn,

    /// <summary>An action of this profile.</summary>
    Own,

    /// <summary>The keyboard's own function is switched off.</summary>
    Off,

    /// <summary>There is no function, and nothing is assigned.</summary>
    Nothing,
}

/// <param name="Caption">Short, for a picture of the key.</param>
/// <param name="Action">What it does, to be used after "to" or "will".</param>
public sealed record BuiltInFunction(string Caption, string Action);

/// <summary>What a key does with Fn held in one profile.</summary>
/// <param name="Binding">The profile's own action, when there is one.</param>
/// <param name="IsFixed">True when this app never changes it.</param>
public sealed record FnKey(FnState State, BuiltInFunction? BuiltIn, Binding? Binding, bool IsFixed);

/// <summary>What the keys do with Fn held. The table and rules are in docs/fn-layer.md.</summary>
public static class FnLayer
{
    // G, Z, left Alt, Win and Fn: Game Mode, recording a macro, calibration, and Win lock.
    private static readonly HashSet<byte> Fixed = [10, 29, 107, 108, Keys.Fn];

    private static readonly Dictionary<byte, BuiltInFunction> Functions = Build();

    /// <summary>True for keys that never get a new action with Fn. A profile that already has one keeps it.</summary>
    public static bool IsFixed(byte key) => Fixed.Contains(key);

    /// <summary>The keyboard's own function, or null when it has none.</summary>
    public static BuiltInFunction? BuiltIn(byte key) => Functions.GetValueOrDefault(key);

    /// <summary>Null when the profile's key assignments can't be read.</summary>
    public static FnKey? Of(Profile profile, byte key)
    {
        if (profile.Assignments.Value is not { } assignments)
        {
            return null;
        }

        BuiltInFunction? builtIn = BuiltIn(key);
        Binding? binding = assignments.Keys.GetValueOrDefault(key)?.WithFn;
        bool isOff = binding is OffBinding
            || (builtIn is not null && AssignmentReader.UsuallyOffWithFn.Contains(key) && profile.KeySwitches.Value?.Keys.TryGetValue(key, out byte bits) == true && (bits & 2) == 0);
        FnState state = binding is not (null or OffBinding) ? FnState.Own
            : builtIn is null ? FnState.Nothing
            : isOff ? FnState.Off : FnState.BuiltIn;
        return new FnKey(state, builtIn, state == FnState.Own ? binding : null, IsFixed(key));
    }

    private static Dictionary<byte, BuiltInFunction> Build()
    {
        var functions = new Dictionary<byte, BuiltInFunction>
        {
            [41] = Send("`"), [45] = Send("F11"), [46] = Send("F12"), [42] = Send("Delete"), [12] = Send("Insert"), [18] = Send("Scroll Lock"),
            [19] = Send("Print Screen"), [47] = Send("Home"), [48] = Send("End"), [49] = Send("Page Up"), [50] = Send("Page Up"), [40] = Send("Page Down"),
            [110] = Send("Up"), [111] = Send("Left"), [101] = Send("Down"), [109] = Send("Right"),
            [43] = new("Rapid Trigger", "turn Rapid Trigger on or off"),
            [57] = new("FlashTap", "turn FlashTap on or off"),
            [10] = new("Game Mode", "turn Game Mode on or off"),
            [11] = new("Press \u2212", "lower the press distance by 0.1 mm, or Rapid Trigger's distance while that is on"),
            [13] = new("Press +", "raise the press distance by 0.1 mm, or Rapid Trigger's distance while that is on"),
            [15] = new("Play / pause", "play or pause"),
            [51] = new("Previous track", "go to the previous track"),
            [52] = new("Next track", "go to the next track"),
            [29] = new("Record macro", "record a macro on the keyboard"),
            [17] = new("Bright \u2212", "lower the brightness by 20%"),
            [16] = new("Bright +", "raise the brightness by 20%"),
            [54] = new("Mute", "mute the sound"),
            [55] = new("Volume down", "turn the volume down"),
            [56] = new("Volume up", "turn the volume up"),
            [108] = new("Win lock", "turn Win lock on or off"),
            [107] = new("Calibrate", "calibrate the keys"),
        };
        for (int i = 0; i < 10; i++)
        {
            functions[(byte)(30 + i)] = Send($"F{i + 1}");
        }

        byte[] profiles = [20, 26, 8, 21, 23]; // Q W E R T
        for (int i = 0; i < profiles.Length; i++)
        {
            functions[profiles[i]] = new($"Profile {i + 1}", $"switch to profile {i + 1}");
        }

        return functions;

        static BuiltInFunction Send(string name) => new(name, $"send {name}");
    }
}
