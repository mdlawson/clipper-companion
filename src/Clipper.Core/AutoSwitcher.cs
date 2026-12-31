using Clipper.Formats;

namespace Clipper.Core;

/// <param name="Game">The game that came to the front, or null when the last one was left.</param>
/// <param name="Change">What was asked of the keyboard, or null when nothing had to change.</param>
/// <param name="Problem">Why the profile is not the wanted one, or null.</param>
public sealed record AutoSwitch(GameRule? Game, ProfileListChange? Change, ListResult? Result, string? Problem);

/// <summary>
/// Decides from the program in front when the keyboard should use another profile, and switches it. A game on the list gets its profile. The one from before comes
/// back when the game was left for a while. A profile that the person chose meanwhile stays. This is the only place that approves a switch
/// without a click: the person's list is the yes to it, and it can only choose the profile in use. Not safe for use from two threads at once.
/// </summary>
public sealed class AutoSwitcher(KeyboardConnector keyboard, ProfileListSaver saver)
{
    /// <summary>A short look at another window changes nothing.</summary>
    public static readonly TimeSpan BeforeLeaving = TimeSpan.FromSeconds(3);

    private GameRule? _front;
    private GameRule? _game;
    private ushort? _before;
    private ushort? _set;
    private TimeSpan? _awaySince;

    /// <summary>Why this keyboard is never switched like this, or null.</summary>
    public string? Problem => keyboard.IsSimulated ? null : NewKinds.ListProblemOf([NewKinds.AutomaticSwitching]);

    /// <summary>A change of the line for the game in front ends its visit, and the profile stays as it is.</summary>
    public GameRules Rules
    {
        get;
        set
        {
            field = value;
            if (_game is not null && !(value.IsOn && value.Rules.Contains(_game)))
            {
                Forget();
            }
        }
    } = GameRules.None;

    public bool IsWatching => Problem is null && Rules is { IsOn: true, Rules.Count: > 0 };

    /// <summary>Tells which program is in front. True when <see cref="Switch"/> should be called, also again later when it wasn't.</summary>
    /// <param name="program">Its full path, or null when that isn't known.</param>
    /// <param name="now">The time of a clock that only runs forward.</param>
    public bool See(string? program, TimeSpan now)
    {
        if (!IsWatching)
        {
            return false;
        }

        _front = Rules.Find(program);
        if (_front is not null)
        {
            _awaySince = null;
            return _front != _game;
        }

        if (_game is null)
        {
            return false;
        }

        _awaySince ??= now;
        return now - _awaySince >= BeforeLeaving;
    }

    /// <summary>Makes the keyboard use the right profile. Tried once for each visit to a game, so that a problem isn't repeated every second.</summary>
    /// <param name="list">The list of profiles as it was read.</param>
    /// <exception cref="KeyboardException">The profile in use couldn't be read.</exception>
    public AutoSwitch Switch(byte[] list)
    {
        if (!IsWatching)
        {
            return new AutoSwitch(null, null, null, Problem);
        }

        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(list);
        ushort? inUse = KeyboardInfo.ReadActiveProfile(keyboard) is { } position && position < ids.Count ? ids[position] : null;
        return _front is { } game ? Enter(game, list, ids, inUse) : Leave(list, ids, inUse);
    }

    private AutoSwitch Enter(GameRule game, byte[] list, IReadOnlyList<ushort> ids, ushort? inUse)
    {
        bool isOurs = _game is not null && _set is not null && inUse == _set;
        _before = isOurs ? _before : inUse; // from one game to the next, the profile from before both comes back
        _set = isOurs ? _set : null;
        _game = game;
        if (inUse is null)
        {
            return new AutoSwitch(game, null, null, "It isn't known which profile the keyboard is using.");
        }

        if (inUse == game.ProfileId)
        {
            _set = inUse;
            return new AutoSwitch(game, null, null, null);
        }

        if (!ids.Contains(game.ProfileId))
        {
            return new AutoSwitch(game, null, null, "Its profile is no longer on the keyboard.");
        }

        AutoSwitch done = Use(game, list, game.ProfileId);
        _set = done.Result!.IsDone ? game.ProfileId : _set;
        return done;
    }

    private AutoSwitch Leave(byte[] list, IReadOnlyList<ushort> ids, ushort? inUse)
    {
        (ushort? before, ushort? set) = (_before, _set);
        Forget();
        return set is not null && inUse == set && before is { } back && back != inUse && ids.Contains(back) ? Use(null, list, back) : new AutoSwitch(null, null, null, null);
    }

    private AutoSwitch Use(GameRule? game, byte[] list, ushort id)
    {
        ProfileListChange change = ProfileListChange.UseForGame(list, id);
        ListResult result = saver.Save(new ListApproval(change));
        return new AutoSwitch(game, change, result, result.Problem);
    }

    private void Forget() => (_game, _before, _set, _awaySince) = (null, null, null, null);
}
