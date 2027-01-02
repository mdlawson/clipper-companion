using System.Diagnostics;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Tombo.Formats;
using Tombo.ViewModels;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Tombo;

/// <summary>Draws a key that moves, and when it is sent with the settings it has and with those that are being tried.</summary>
public sealed partial class LiveView : UserControl
{
    private const double LaneHeight = 10;

    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(LiveEditor), typeof(LiveView), new PropertyMetadata(null, (d, e) => ((LiveView)d).OnEditorChanged((LiveEditor?)e.OldValue, (LiveEditor?)e.NewValue)));

    public static readonly DependencyProperty IsRunningProperty = DependencyProperty.Register(
        nameof(IsRunning), typeof(bool), typeof(LiveView), new PropertyMetadata(false, (d, _) => ((LiveView)d).StartOrStop()));

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _watch = new();
    private readonly (TextBlock Name, Path Lane, TextBlock Count)[] _rows;

    public LiveView()
    {
        InitializeComponent();
        _rows = [(Name0, Lane0, Count0), (Name1, Lane1, Count1), (Name2, Lane2, Count2), (Name3, Lane3, Count3)];
        _timer.Tick += (_, _) => OnTick();
        Unloaded += (_, _) => _timer.Stop();
        Loaded += (_, _) => StartOrStop();
    }

    public LiveEditor Editor
    {
        get => (LiveEditor)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    /// <summary>Only while it is on show, so that it costs nothing otherwise.</summary>
    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    private void OnEditorChanged(LiveEditor? old, LiveEditor? now)
    {
        if (old is not null)
        {
            old.Moved -= OnMoved;
        }

        if (now is not null)
        {
            now.Moved += OnMoved;
        }
    }

    private void OnMoved(object? sender, EventArgs e) => Draw();

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private void StartOrStop()
    {
        if (IsRunning && IsLoaded)
        {
            _watch.Restart();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnTick()
    {
        TimeSpan passed = _watch.Elapsed;
        _watch.Restart();
        if (XamlRoot?.IsHostVisible == true)
        {
            Editor?.Tick(passed < TimeSpan.FromMilliseconds(200) ? passed : _timer.Interval); // it may have been stopped for long
        }
    }

    private void Draw()
    {
        double width = Board.ActualWidth, height = Board.ActualHeight;
        if (Editor is not { } editor || !IsRunning || width <= 0 || height <= 0)
        {
            return;
        }

        double Across(int index) => width * index / LiveEditor.SamplesShown;
        double Down(double millimetres) => height * millimetres / KeyPressModel.Travel;
        IReadOnlyList<LiveSample> samples = editor.Samples;
        int start = LiveEditor.SamplesShown - samples.Count; // the newest is at the right edge
        var first = new PointCollection();
        var second = new PointCollection();
        for (int i = 0; i < samples.Count; i++)
        {
            first.Add(new Point(Across(start + i + 1), Down(samples[i].First)));
            if (editor.HasPair)
            {
                second.Add(new Point(Across(start + i + 1), Down(samples[i].Second)));
            }
        }

        (FirstLine.Points, SecondLine.Points) = (first, second);
        double press = double.IsNaN(editor.Press) ? 0 : Down(editor.Press);
        (PressLine.X1, PressLine.X2, PressLine.Y1, PressLine.Y2) = (0, width, press, press);

        IReadOnlyList<string> lanes = editor.Lanes;
        IReadOnlyList<int> presses = editor.Presses;
        for (int row = 0; row < _rows.Length; row++)
        {
            bool isUsed = row < lanes.Count;
            (TextBlock name, Path lane, TextBlock count) = _rows[row];
            name.Text = isUsed ? lanes[row] : "";
            count.Text = isUsed ? $"{presses[row]}" : "";
            AutomationProperties.SetName(count, isUsed ? $"{lanes[row]}, {presses[row]} presses" : "");
            lane.Data = isUsed ? Bars(row) : null;
        }

        GeometryGroup Bars(int row)
        {
            var bars = new GeometryGroup();
            int? from = null;
            for (int i = 0; i <= samples.Count; i++)
            {
                bool isSent = i < samples.Count && row < samples[i].Sent.Count && samples[i].Sent[row];
                if (isSent)
                {
                    from ??= i;
                }
                else if (from is { } begin)
                {
                    bars.Children.Add(new RectangleGeometry { Rect = new Rect(Across(start + begin), 0, Across(i - begin), LaneHeight) });
                    from = null;
                }
            }

            return bars;
        }
    }
}
