using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Tombo.ViewModels;

namespace Tombo;

/// <summary>The settings to try on a key. <see cref="LiveView"/> shows what they do.</summary>
public sealed partial class LivePanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(LiveEditor), typeof(LivePanel), new PropertyMetadata(null));

    public LivePanel()
    {
        InitializeComponent();
        foreach (NumberBox box in (NumberBox[])[DistanceBox, RapidPressBox, RapidReleaseBox])
        {
            box.NumberFormatter = PressPanel.Tenths();
        }
    }

    public LiveEditor Editor
    {
        get => (LiveEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }
}
