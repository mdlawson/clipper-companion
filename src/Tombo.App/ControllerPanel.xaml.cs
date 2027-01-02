using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Tombo.ViewModels;

namespace Tombo;

public sealed partial class ControllerPanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(ControllerEditor), typeof(ControllerPanel), new PropertyMetadata(null));

    public ControllerPanel() => InitializeComponent();

    public ControllerEditor Editor
    {
        get => (ControllerEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }
}
