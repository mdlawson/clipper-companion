using Clipper.Formats;
using ClipperCompanion.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace ClipperCompanion;

/// <summary>
/// A picture of the keyboard made of plain buttons. A click selects one key. Ctrl or Shift adds to the selection, as does
/// dragging over keys. Ctrl+A selects all, and Escape none.
/// </summary>
public sealed partial class KeyboardView : UserControl
{
    private const double Unit = 64;
    private const double Gap = 4;

    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(
        nameof(Keys), typeof(object), typeof(KeyboardView), new PropertyMetadata(null, (d, _) => ((KeyboardView)d).ShowKeys()));

    public static readonly DependencyProperty SelectedKeysProperty = DependencyProperty.Register(
        nameof(SelectedKeys), typeof(object), typeof(KeyboardView), new PropertyMetadata(null, (d, _) => ((KeyboardView)d).ShowSelection()));

    private readonly List<(PlacedKey Key, ToggleButton Button)> _buttons = [];
    private Point? _pressedAt;
    private Point _last;
    private bool _isDragging;
    private bool? _isAdding;

    public KeyboardView()
    {
        InitializeComponent();

        // The buttons handle these events first, and keep the pointer while it is down.
        Board.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), handledEventsToo: true);
        Board.AddHandler(PointerMovedEvent, new PointerEventHandler(OnPointerMoved), handledEventsToo: true);
        Board.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnPointerReleased), handledEventsToo: true);
    }

    /// <summary>Raised by Ctrl+A.</summary>
    public event EventHandler? SelectAllRequested;

    public IReadOnlyList<PlacedKey>? Keys
    {
        get => (IReadOnlyList<PlacedKey>?)GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    /// <summary>The codes of the selected keys.</summary>
    public IReadOnlyList<byte> SelectedKeys
    {
        get => (IReadOnlyList<byte>?)GetValue(SelectedKeysProperty) ?? [];
        set => SetValue(SelectedKeysProperty, value);
    }

    public static Brush? Swatch(Rgba? colour) => colour is { } c ? new SolidColorBrush(Color.FromArgb(255, c.R, c.G, c.B)) : null;

    public static Visibility SwatchVisibility(Rgba? colour) => colour is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The legend in <see cref="AssignmentPanel"/> has the same symbols.</summary>
    public static string MarkGlyph(KeyMark mark) => mark switch
    {
        KeyMark.OwnAction => "\uE70F", // pencil
        KeyMark.Off => "\uE711", // cross
        KeyMark.Fixed => "\uE72E", // lock
        _ => "",
    };

    private void ShowKeys()
    {
        IReadOnlyList<PlacedKey> keys = Keys ?? [];

        // Keep the buttons, and so the keyboard focus, unless the layout itself changed.
        if (!keys.Select(Place).SequenceEqual(_buttons.Select(b => Place(b.Key))))
        {
            Board.Children.Clear();
            _buttons.Clear();
            foreach (PlacedKey key in keys)
            {
                ToggleButton button = MakeButton(key);
                Board.Children.Add(button);
                _buttons.Add((key, button));
            }

            Board.Width = keys.Count == 0 ? 0 : (keys.Max(k => k.X + k.Width) * Unit) - Gap;
            Board.Height = keys.Count == 0 ? 0 : (keys.Max(k => k.Row + k.Height) * Unit) - Gap;
            MaxWidth = Board.Width; // never larger than life
        }

        for (int i = 0; i < keys.Count; i++)
        {
            ToggleButton button = _buttons[i].Button;
            button.Content = keys[i].Picture;
            AutomationProperties.SetName(button, keys[i].Picture.Description);
            ToolTipService.SetToolTip(button, keys[i].Picture.Description);
        }

        ShowSelection();

        static (byte, double, int, double, double) Place(PlacedKey key) => (key.Code, key.X, key.Row, key.Width, key.Height);
    }

    private ToggleButton MakeButton(PlacedKey key)
    {
        var button = new ToggleButton
        {
            Width = (key.Width * Unit) - Gap,
            Height = (key.Height * Unit) - Gap,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            ContentTemplate = (DataTemplate)Resources["KeyTemplate"],
        };
        AutomationProperties.SetAutomationId(button, $"Key{key.Code}");
        Canvas.SetLeft(button, key.X * Unit);
        Canvas.SetTop(button, key.Row * Unit);
        button.Click += (_, _) => OnKeyClicked(key.Code);
        return button;
    }

    private void ShowSelection()
    {
        foreach ((PlacedKey key, ToggleButton button) in _buttons)
        {
            button.IsChecked = SelectedKeys.Contains(key.Code);
        }
    }

    private static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>
    /// Whether to add to the selection. For the mouse it is what was held when the button went down: by the time of the click,
    /// Ctrl may have been let go.
    /// </summary>
    private bool IsAdding => _isAdding ?? (IsDown(VirtualKey.Control) || IsDown(VirtualKey.Shift));

    private void OnKeyClicked(byte key)
    {
        if (_isDragging)
        {
            _isDragging = false; // the end of a drag also clicks the key it started on
        }
        else if (IsAdding)
        {
            SelectedKeys = SelectedKeys.Contains(key) ? [.. SelectedKeys.Where(other => other != key)] : [.. SelectedKeys, key];
        }
        else
        {
            SelectedKeys = SelectedKeys is [var only] && only == key ? [] : [key];
        }

        ShowSelection(); // a button changes its own look when it is clicked
    }

    private void OnBoardKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.A && IsDown(VirtualKey.Control))
        {
            SelectAllRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Key == VirtualKey.Escape && SelectedKeys.Count > 0)
        {
            SelectedKeys = [];
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Board);
        _isDragging = false;
        _isAdding = (e.KeyModifiers & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift)) != 0;
        _pressedAt = point.Properties.IsLeftButtonPressed ? point.Position : null;
        _last = point.Position;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Board);
        if (_pressedAt is not { } start || !point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!_isDragging)
        {
            if (KeyAt(start) == KeyAt(point.Position))
            {
                return;
            }

            _isDragging = true;
            if (!IsAdding)
            {
                SelectedKeys = [];
            }
        }

        // Every key between the last position and this one, so that a fast drag skips none.
        double x = point.Position.X - _last.X, y = point.Position.Y - _last.Y;
        int steps = Math.Max(1, (int)(Math.Sqrt((x * x) + (y * y)) / 10));
        byte[] found = [.. Enumerable.Range(0, steps + 1).Select(i => KeyAt(new Point(_last.X + (x * i / steps), _last.Y + (y * i / steps)))).OfType<byte>()];
        _last = point.Position;
        IReadOnlyList<byte> selected = [.. SelectedKeys.Union(found)];
        if (selected.Count != SelectedKeys.Count)
        {
            SelectedKeys = selected;
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _pressedAt = null;

        // The click, if there is one, comes before anything queued here.
        DispatcherQueue.TryEnqueue(() =>
        {
            _isAdding = null;
            if (_isDragging)
            {
                _isDragging = false;
                ShowSelection();
            }
        });
    }

    private byte? KeyAt(Point position) =>
        (Keys ?? []).Where(key => position.X >= key.X * Unit && position.X < ((key.X + key.Width) * Unit) - Gap && position.Y >= key.Row * Unit && position.Y < ((key.Row + key.Height) * Unit) - Gap)
            .Select(key => (byte?)key.Code).FirstOrDefault();
}
