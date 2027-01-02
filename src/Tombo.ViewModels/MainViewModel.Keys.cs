using Tombo.Core;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>
/// Follows the keyboard's keys for "Try keys", while the person has chosen that and the page is on show. The keyboard can do nothing else meanwhile, so everything else
/// that needs it ends this first. It goes on by itself afterwards.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>It ends this long after the page last asked for it, such as when the window was hidden.</summary>
    private static readonly TimeSpan EndsAfter = TimeSpan.FromSeconds(1);

    private readonly Func<IReadOnlyList<string>> _otherPrograms;
    private CancellationTokenSource? _following;

    /// <summary>Whether this app's window is the one that is used. Keys are only followed then, because it can disturb typing and games.</summary>
    public bool IsInFront
    {
        get;
        set
        {
            field = value;
            if (!value)
            {
                _following?.Cancel();
            }
        }
    } = true;

    /// <summary>Waits until nothing else uses the keyboard. What only follows the keys gives way.</summary>
    private Task TakeKeyboardAsync()
    {
        _following?.Cancel();
        return _keyboardLock.WaitAsync();
    }

    /// <summary>Called many times a second while the keys should be followed.</summary>
    private void KeepFollowing()
    {
        if (_following is { } running)
        {
            if (!running.IsCancellationRequested)
            {
                running.CancelAfter(EndsAfter);
            }
        }
        else if (!IsInFront)
        {
            Viewer.Live.ShowFollowing("Paused while another window is in front.");
        }
        else if (State != ConnectionState.Connected || _onKeyboard is not { } source)
        {
            Viewer.Live.ShowFollowing(State == ConnectionState.Connecting ? "Connecting…" : "The keyboard is not connected.");
        }
        else if (WhyNotToFollow(source.Model) is { } problem)
        {
            Viewer.Live.ShowFollowing(problem);
        }
        else if (!IsSaving && !IsBackingUp && _keyboardLock.Wait(0))
        {
            _ = FollowKeysAsync();
        }
    }

    // Stopping makes the keyboard load its profile again, which could freeze it with too many layers.
    private string? WhyNotToFollow(KeyboardModel model) => KeyReadings.ProblemOf(_keyboard, model)
        ?? (FirmwareVersion != model.Firmware ? $"Only the keys of keyboards with firmware {model.Firmware} can be followed."
            : MayFreeze ? "The keyboard has a profile with too many colours and effects. Its keys can be followed after that is solved."
            : !_canFollow ? "Refresh first, because the keyboard did not answer." : null);

    /// <summary>The keyboard is already taken. This gives it back.</summary>
    private async Task FollowKeysAsync()
    {
        using var following = new CancellationTokenSource(EndsAfter);
        _following = following;
        Viewer.Live.ShowFollowing("", isFollowing: true);
        try
        {
            await Task.Run(() => KeyReadings.Run(_keyboard, _otherPrograms, Viewer.Live.Hear, following.Token));
            Viewer.Live.ShowFollowing("");
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            if (e is KeyboardFrozenException)
            {
                _canFollow = false;
                ShowStuck();
            }

            Viewer.Live.ShowFollowing($"{e.Message} Refresh to go on.", hasFailed: true);
        }
        finally
        {
            _following = null;
            _keyboardLock.Release();
        }
    }
}
