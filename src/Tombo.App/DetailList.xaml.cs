using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Tombo.Formats;

namespace Tombo;

/// <summary>Names and values, one below the other.</summary>
public sealed partial class DetailList : UserControl
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(object), typeof(DetailList), new PropertyMetadata(null));

    public DetailList()
    {
        InitializeComponent();
    }

    public IReadOnlyList<Detail>? Items
    {
        get => (IReadOnlyList<Detail>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }
}
