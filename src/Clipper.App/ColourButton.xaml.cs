using Clipper.Formats;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClipperCompanion;

/// <summary>A button that opens a colour picker. Nothing changes until "Use this colour" is pressed.</summary>
public sealed partial class ColourButton : UserControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(ColourButton), new PropertyMetadata(""));

    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(nameof(Colour), typeof(string), typeof(ColourButton), new PropertyMetadata("#000000"));

    public static readonly DependencyProperty IdProperty = DependencyProperty.Register(nameof(Id), typeof(string), typeof(ColourButton), new PropertyMetadata(""));

    public ColourButton()
    {
        InitializeComponent();
    }

    /// <summary>Gets the colour, like "#ff8000".</summary>
    public event EventHandler<string>? ColourChosen;

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Colour
    {
        get => (string)GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    /// <summary>The button's automation id.</summary>
    public string Id
    {
        get => (string)GetValue(IdProperty);
        set => SetValue(IdProperty, value);
    }

    /// <summary>False when the button offers a colour rather than showing the current one.</summary>
    public bool IsColourShown { get; set; } = true;

    public static string SpokenName(string label, string colour, bool isColourShown) => isColourShown ? $"{label}, {Rgba.Parse(colour)}" : label;

    public static Brush? Swatch(string colour) => KeyboardView.Swatch(Rgba.Parse(colour));

    private void OnOpening(object? sender, object e)
    {
        Rgba colour = Rgba.Parse(Colour);
        Colours.Color = Color.FromArgb(255, colour.R, colour.G, colour.B);
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        Color colour = Colours.Color;
        Picker.Hide();
        ColourChosen?.Invoke(this, new Rgba(colour.R, colour.G, colour.B, 255).ToHex());
    }
}
