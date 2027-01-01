using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Tombo.ViewModels;
using Windows.Globalization.NumberFormatting;

namespace Tombo;

public sealed partial class SettingsPanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(SettingsViewModel), typeof(SettingsPanel), new PropertyMetadata(null));

    public SettingsPanel()
    {
        InitializeComponent();
        foreach (NumberBox box in (NumberBox[])[DistanceBox, RapidPressBox, RapidReleaseBox])
        {
            box.NumberFormatter = new DecimalFormatter { FractionDigits = 1, IntegerDigits = 1, NumberRounder = new IncrementNumberRounder { Increment = 0.1 } };
        }
    }

    public SettingsViewModel Editor
    {
        get => (SettingsViewModel)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void OnGameColour(object? sender, string colour) => Editor.SetGameColour(colour);

    private void OnFlashTapColour(object? sender, string colour) => Editor.SetFlashTapColour(colour);
}
