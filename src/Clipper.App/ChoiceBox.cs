using System.ComponentModel;
using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClipperCompanion;

/// <summary>A combo box that shows a <see cref="ViewModels.Choice"/>.</summary>
public sealed partial class ChoiceBox : ComboBox
{
    public static readonly DependencyProperty ChoiceProperty = DependencyProperty.Register(
        nameof(Choice), typeof(Choice), typeof(ChoiceBox), new PropertyMetadata(null, (d, e) => ((ChoiceBox)d).OnChoiceChanged((Choice?)e.OldValue, (Choice?)e.NewValue)));

    private bool _isShowing;

    public ChoiceBox()
    {
        SelectionChanged += (_, _) =>
        {
            if (!_isShowing && Choice is { } choice)
            {
                choice.SelectedIndex = SelectedIndex;
            }
        };
    }

    public Choice? Choice
    {
        get => (Choice?)GetValue(ChoiceProperty);
        set => SetValue(ChoiceProperty, value);
    }

    private void OnChoiceChanged(Choice? old, Choice? now)
    {
        if (old is not null)
        {
            old.PropertyChanged -= OnPropertyChanged;
        }

        if (now is not null)
        {
            now.PropertyChanged += OnPropertyChanged;
        }

        ShowChoice();
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e) => ShowChoice();

    private void ShowChoice()
    {
        _isShowing = true;
        if (!ReferenceEquals(ItemsSource, Choice?.Items))
        {
            ItemsSource = Choice?.Items;
        }

        SelectedIndex = Choice?.SelectedIndex is { } index && index < Choice.Items.Count ? index : -1;
        _isShowing = false;
    }
}
