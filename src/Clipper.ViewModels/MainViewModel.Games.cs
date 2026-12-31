using System.Diagnostics;
using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>Switching for games: which is on the person's list, and what is said about it.</summary>
public sealed partial class MainViewModel
{
    private readonly AutoSwitcher _switcher;
    private bool _isSwitching;

    /// <summary>What was said last about switching for a game, so that it goes away once that works again.</summary>
    private string? _gameMessage;

    /// <summary>
    /// Tells which program is in front, about twice a second while <see cref="IsWatchingGames"/>. When a game on the person's list came or went, the keyboard gets
    /// the profile for it. That waits for a save, and nothing is sent after a failure until the next refresh.
    /// </summary>
    public async Task SwitchForGameAsync(string? program)
    {
        if (_isSwitching || !_switcher.See(program, Stopwatch.GetElapsedTime(0)) || State != ConnectionState.Connected || !_canFollow || MayFreeze || IsSaving || IsBackingUp
            || _onKeyboard is not { } source || source.StoredFileOf(FileReferences.ProfileListId) is not { } list || !_keyboardLock.Wait(0))
        {
            return;
        }

        _isSwitching = true;
        try
        {
            AutoSwitch done = await Task.Run(() => _switcher.Switch(list));
            if (source == _onKeyboard)
            {
                ShowSwitch(done, source, list);
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            _canFollow = false;
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
            }

            SayAboutGame("Not switched for a game", $"{e.Message} Refresh to go on.", BackupOutcome.Failed);
        }
        finally
        {
            _isSwitching = false;
            _keyboardLock.Release();
        }
    }

    private void ShowSwitch(AutoSwitch done, ProfileSource source, byte[] list)
    {
        if (done is { Change.UsedId: { } used, Result: { Outcome: ListOutcome.Done, IsModeUncertain: false, Problem: null } })
        {
            source.SwitchTo(FileReferences.ProfileIds(list).ToList().IndexOf(used)); // nothing else changed
            ShowEdits();
        }

        if (done.Problem is null && done.Result?.IsModeUncertain != true)
        {
            if (_gameMessage is not null && Result.Detail == _gameMessage)
            {
                Result.Close();
            }

            _gameMessage = null;
            return;
        }

        if (done.Result is not { } result || done.Change?.UsedId is not { } id)
        {
            SayAboutGame($"Not switched for {done.Game?.Name}", done.Problem!, BackupOutcome.SavedWithProblems);
            return;
        }

        string name = source.Entries.FirstOrDefault(entry => entry.FileId == id)?.Profile?.Name ?? "its profile";
        if (result.IsFrozen)
        {
            ShowStuck();
        }

        _canFollow &= result is { Outcome: ListOutcome.NotChanged, IsModeUncertain: false }; // otherwise it is better to read everything again
        (string title, string detail, BackupOutcome outcome) = SaveMessages.For(result, name, done.Change);
        SayAboutGame(done.Game is { } game && !result.IsDone ? $"{title} for {game.Name}" : title, detail, outcome);
        if (result.IsFrozen || result.IsModeUncertain)
        {
            _unplug.Expect(Result.Detail, result.IsFrozen);
        }
    }

    private void SayAboutGame(string title, string detail, BackupOutcome outcome)
    {
        Result.Close();
        Result.Say(title, detail, outcome);
        _gameMessage = detail;
    }

    /// <summary>Gets the list ready to be shown.</summary>
    public Task LoadGamesAsync()
    {
        IReadOnlyList<ProfileEntry> entries = (_onKeyboard ?? _lastOnKeyboard)?.Entries ?? [];
        string paused = _switcher.Problem ?? (State != ConnectionState.Connected ? "The keyboard is not connected."
            : MayFreeze ? "A profile has more lighting layers than the keyboard can clear. Follow the note about it first."
            : !_canFollow ? "The keyboard did not answer as expected. Refresh to go on." : "");
        return Games.LoadAsync([.. entries.Select((entry, i) => new ProfileChoice(entry.FileId, entry.Profile?.Name ?? $"Profile {i + 1}"))], paused);
    }

    /// <summary>The list counts even when it can't be kept: a line that was removed must not switch any more.</summary>
    private async Task<string> UseGamesAsync(GameRules rules, GameRulesStore store)
    {
        await _keyboardLock.WaitAsync(); // a switch may be under way
        try
        {
            _switcher.Rules = rules;
        }
        finally
        {
            _keyboardLock.Release();
        }

        try
        {
            await Task.Run(() => store.Save(rules));
            return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The list counts until the app is closed, but could not be saved. {e.Message}";
        }
    }
}
