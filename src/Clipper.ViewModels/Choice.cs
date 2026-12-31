using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>A drop-down list. Tells about a choice only when a person made it.</summary>
public sealed partial class Choice(Action<string> chosen) : ObservableObject
{
    private bool _isShowing;

    [ObservableProperty]
    public partial IReadOnlyList<string> Items { get; private set; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    /// <param name="selected">Added to the list when it isn't there. Null for nothing selected.</param>
    public void Show(IReadOnlyList<string> items, string? selected)
    {
        _isShowing = true;
        IReadOnlyList<string> wanted = selected is null || items.Contains(selected) ? items : [.. items, selected];
        if (!wanted.SequenceEqual(Items))
        {
            Items = wanted;
        }

        SelectedIndex = selected is null ? -1 : wanted.ToList().IndexOf(selected);
        _isShowing = false;
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (!_isShowing && value >= 0)
        {
            chosen(Items[value]);
        }
    }
}
