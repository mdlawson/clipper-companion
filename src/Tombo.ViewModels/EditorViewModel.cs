using CommunityToolkit.Mvvm.ComponentModel;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>
/// The controls of one view. Its properties read straight from the edited profile, so after every change they are all
/// announced again.
/// </summary>
public abstract class EditorViewModel(ProfileViewModel owner) : ObservableObject
{
    private bool _isRefreshing;

    protected ProfileEdits? Edits => owner.Edits;

    protected IReadOnlyList<byte> Selected => owner.SelectedKeys;

    protected bool IsFnLayer => owner.IsFnLayer;

    protected bool IsRefreshing => _isRefreshing;

    public void Refresh()
    {
        _isRefreshing = true;
        OnRefresh();
        OnPropertyChanged(string.Empty);
        _isRefreshing = false;
    }

    protected virtual void OnRefresh()
    {
    }

    /// <summary>Controls write their value back while they are being refreshed. That isn't a change.</summary>
    protected void Change(Action<ProfileEdits> change)
    {
        if (!_isRefreshing)
        {
            owner.Change(change);
        }
    }

    /// <summary>For number boxes, which hold NaN when they are empty.</summary>
    protected void ChangeNumber(double value, double shown, Action<ProfileEdits> change)
    {
        if (_isRefreshing || value.Equals(shown))
        {
            return;
        }

        if (double.IsNaN(value))
        {
            owner.RefreshSoon();
        }
        else
        {
            owner.Change(change);
        }
    }

    /// <summary>The value all of them share, or null when they differ or there are none.</summary>
    protected static T? Common<T>(IEnumerable<T> values)
        where T : struct =>
        values.Distinct().Take(2).ToArray() is [var only] ? only : null;
}
