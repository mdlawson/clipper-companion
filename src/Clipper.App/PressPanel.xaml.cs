using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Globalization.NumberFormatting;

namespace ClipperCompanion;

public sealed partial class PressPanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(PressEditor), typeof(PressPanel), new PropertyMetadata(null));

    public PressPanel()
    {
        InitializeComponent();
        foreach (NumberBox box in (NumberBox[])[DistanceBox, RapidPressBox, RapidReleaseBox])
        {
            box.NumberFormatter = new DecimalFormatter { FractionDigits = 1, IntegerDigits = 1, NumberRounder = new IncrementNumberRounder { Increment = 0.1 } };
        }
    }

    public PressEditor Editor
    {
        get => (PressEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void OnRapidTrigger(object sender, RoutedEventArgs e) => Editor.ToggleRapidTrigger();

    private void OnContinuous(object sender, RoutedEventArgs e) => Editor.ToggleContinuous();

    private void OnFlashTapColour(object? sender, string colour) => Editor.SetFlashTapColour(colour);
}
