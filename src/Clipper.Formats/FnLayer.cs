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

/// <summary>What a key does with Fn held in one profile.</summary>
/// <param name="Binding">The profile's own action, when there is one.</param>
/// <param name="IsFixed">True when this app never changes it.</param>
public sealed record FnKey(FnState State, BuiltInFunction? BuiltIn, Binding? Binding, bool IsFixed);

/// <summary>What the keys do with Fn held. The table and rules are in docs/fn-layer.md.</summary>
public static class FnLayer
{
    /// <summary>Null when the profile's key assignments can't be read.</summary>
    public static FnKey? Of(Profile profile, byte key)
    {
        if (profile.Assignments.Value is not { } assignments)
        {
            return null;
        }

        FnTable table = profile.Model.Fn;
        BuiltInFunction? builtIn = table.BuiltIn(key);
        Binding? binding = assignments.Keys.GetValueOrDefault(key)?.WithFn;
        bool isOff = binding is OffBinding
            || (builtIn is not null && table.IsUsuallyOff(key) && profile.KeySwitches.Value?.Keys.TryGetValue(key, out byte bits) == true && (bits & 2) == 0);
        FnState state = binding is not (null or OffBinding) ? FnState.Own
            : builtIn is null ? FnState.Nothing
            : isOff ? FnState.Off : FnState.BuiltIn;
        return new FnKey(state, builtIn, state == FnState.Own ? binding : null, table.IsFixed(key));
    }
}
