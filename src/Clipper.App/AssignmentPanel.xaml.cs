using System.Diagnostics;
using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Globalization.NumberFormatting;

namespace ClipperCompanion;

public sealed partial class AssignmentPanel : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(AssignmentEditor), typeof(AssignmentPanel), new PropertyMetadata(null));

    public AssignmentPanel()
    {
        InitializeComponent();
        DeepBox.NumberFormatter = new DecimalFormatter { FractionDigits = 1, IntegerDigits = 1, NumberRounder = new IncrementNumberRounder { Increment = 0.1 } };
    }

    public AssignmentEditor Editor
    {
        get => (AssignmentEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        Editor.ToggleRecording();
        RecordButton.Focus(FocusState.Programmatic); // the keys arrive where the focus is
    }

    // While it records, every key belongs to the macro, also Space and Tab.
    private void OnRecordKey(object sender, KeyRoutedEventArgs e)
    {
        if (Editor.IsRecording)
        {
            e.Handled = true;
            Editor.Record((int)e.KeyStatus.ScanCode, e.KeyStatus.IsExtendedKey, !e.KeyStatus.IsKeyReleased, Stopwatch.GetElapsedTime(0));
        }
    }

    private void OnRecordLostFocus(object sender, RoutedEventArgs e) => Editor.StopRecording();
}
