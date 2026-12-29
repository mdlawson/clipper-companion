using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClipperCompanion;

public sealed partial class LightingPanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(LightingEditor), typeof(LightingPanel), new PropertyMetadata(null));

    public LightingPanel()
    {
        InitializeComponent();
    }

    public LightingEditor Editor
    {
        get => (LightingEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public static string PaletteId(string name) => "Palette" + name.Replace(" ", "");

    public static string IndicatorId(string id) => "Indicator-" + id;

    private void OnPaletteColour(object sender, RoutedEventArgs e)
    {
        if (Editor.CanPaint)
        {
            Editor.Paint((string)((Button)sender).Tag);
        }
    }

    private void OnOtherColour(object? sender, string colour) => Editor.Paint(colour);

    private void OnNoLight(object sender, RoutedEventArgs e) => Editor.Paint(null);

    private void OnEffectColour(object? sender, string colour) => Editor.SetEffectColour((ColourSlot)((ColourButton)sender!).Tag, colour);

    private void OnIndicatorColour(object? sender, string colour) => Editor.SetIndicator((ColourSlot)((ColourButton)sender!).Tag, colour);
}
