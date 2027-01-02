using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace Tombo;

/// <summary>A picture of how far a stick or trigger goes for how far its key is pressed.</summary>
public sealed partial class CurveView : UserControl
{
    private const double Size = 160;

    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
        nameof(Shape), typeof(object), typeof(CurveView), new PropertyMetadata(null, (d, _) => ((CurveView)d).Draw()));

    public CurveView() => InitializeComponent();

    /// <summary>In percent.</summary>
    public IReadOnlyList<(int Depth, int Output)>? Shape
    {
        get => (IReadOnlyList<(int Depth, int Output)>?)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    private void Draw()
    {
        var points = new PointCollection();
        foreach ((int depth, int output) in Shape ?? [])
        {
            points.Add(new Point(depth / 100.0 * Size, Size - (output / 100.0 * Size)));
        }

        Curve.Points = points;
    }
}
