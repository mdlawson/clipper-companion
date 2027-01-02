using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>Which keys are a part of the controller, and how its sticks and triggers follow them.</summary>
public sealed class ControllerEditor : EditorViewModel
{
    private const string NotOnIt = "Not on the controller";
    private static readonly string[] Parts = ["Left stick", "Right stick", "Left trigger", "Right trigger"];
    private const double UsualPress = 2;
    private int _part;
    private ControllerMode? _mode;

    public ControllerEditor(ProfileViewModel owner)
        : base(owner)
    {
        Target = new Choice(name => Change(edits => edits.SetControllerKeys([.. Selected], name == NotOnIt ? null : name)));
        Part = new Choice(name =>
        {
            _part = Array.IndexOf(Parts, name);
            owner.RefreshSoon();
        });
        Curve = new Choice(name =>
        {
            string chosen = ControllerCurve.Names.First(curve => Capital(curve) == name);
            SetCurve(new ControllerCurve(chosen, chosen == ControllerCurve.Custom ? Now.Shape : null));
        });
    }

    public Choice Target { get; }

    /// <summary>Which stick or trigger the settings below are for.</summary>
    public Choice Part { get; }

    public Choice Curve { get; }

    public ObservableCollection<CurvePointRow> Points { get; } = [];

    /// <summary>What the curve goes through, in percent.</summary>
    public IReadOnlyList<(int Depth, int Output)> Shape => Now.Shape;

    /// <summary>Where the middle of the curve is on the key. The percentages follow the sensor, so it is much deeper than half the way.</summary>
    public string DepthText => Edits is null ? "" : $"50 % is about {Depth(50)} mm down, because the keyboard's sensor changes most near the bottom.";

    public bool CanSetTarget => HasController && Selected.Count > 0 && Edits!.Document.CanChangeActions && !Selected.Any(Edits.Model.KeysWithoutActions.Contains);

    public bool HasController => Edits?.Model.HasController == true;

    public string Help => Edits is null ? "This profile can only be looked at."
        : !HasController ? $"This app does not know how the {Edits.Model.Name} is a controller."
        : !Edits.Document.CanChangeActions ? "This profile has key actions this app does not know. They are all kept as they are."
        : Selected.Count == 0 ? "Select keys to put them on the controller."
        : !CanSetTarget ? "One of the selected keys can't be changed."
        : Selected.Count == 1 ? "Changes apply to the selected key." : $"Changes apply to the {Selected.Count} selected keys.";

    /// <summary>Whether the keyboard is a controller now, and what that means for its keys.</summary>
    public string ModeText => !HasController ? "" : _mode switch
    {
        null => "",
        { IsOn: false } => "The keyboard is not a controller now, so these keys type as usual. Turn the controller on under “Keyboard and Game Mode settings”.",
        { KeysAlsoType: true } => "The keyboard is a controller now. Its controller keys also type.",
        _ => "The keyboard is a controller now. Its controller keys don't type.",
    };

    public bool IsCustom => Now.Name == ControllerCurve.Custom;

    public bool CanAddPoint => IsCustom && Now.Shape.Count < ControllerCurve.MaxPoints && WidestGap > 1;

    public bool IsStick => _part < 2;

    public bool? IsSquare => Stick.IsSquare;

    public bool? DeeperWins => Stick.DeeperWins;

    public bool? HasDiagonal => Stick.Diagonal is not null;

    public bool IsDiagonalOn => Stick.Diagonal is not null;

    public double Diagonal
    {
        get => Stick.Diagonal ?? double.NaN;
        set => ChangeNumber(value, Diagonal, edits => edits.SetController(all => WithStick(all, Stick with { Diagonal = (int)Math.Round(value) })));
    }

    /// <summary>Where the part that is shown starts: at the press distance of its first key, or of most keys.</summary>
    private double Press => Edits?.Document is not { Press: { } press } document ? UsualPress
        : (document.Remap ?? []).Where(entry => entry.Value.StartsWith(Parts[_part], StringComparison.OrdinalIgnoreCase) && ControllerTargets.IsAnalog(entry.Value)).Select(entry => press.Of(entry.Key)).FirstOrDefault()
            ?? press.Default ?? UsualPress;

    private string Depth(int percent) => percent == 0 ? Press.ToString("0.0", CultureInfo.InvariantCulture)
        : KeyTravel.FromController(percent / 100.0, Press).ToString("0.0", CultureInfo.InvariantCulture);

    private ControllerSettings Settings => Edits?.Document.Controller ?? ControllerSettings.Standard;

    private StickSettings Stick => _part == 1 ? Settings.RightStick : Settings.LeftStick;

    private ControllerCurve Now => _part switch { 2 => Settings.LeftTrigger, 3 => Settings.RightTrigger, _ => Stick.Curve };

    private int WidestGap => Now.Shape.Zip(Now.Shape.Skip(1)).Max(pair => pair.Second.Depth - pair.First.Depth);

    /// <param name="mode">What the keyboard is now, or null when that isn't known.</param>
    public void ShowMode(ControllerMode? mode)
    {
        if (mode != _mode)
        {
            _mode = mode;
            OnPropertyChanged(nameof(ModeText));
        }
    }

    public void ToggleSquare() => SetStick(Stick with { IsSquare = !Stick.IsSquare });

    public void ToggleDeeperWins() => SetStick(Stick with { DeeperWins = !Stick.DeeperWins });

    public void ToggleDiagonal() => SetStick(Stick with { Diagonal = Stick.Diagonal is null ? 45 : null });

    /// <summary>In the middle of the widest gap, and on the line that is there.</summary>
    public void AddPoint()
    {
        if (CanAddPoint)
        {
            (int Depth, int Output)[] shape = [.. Now.Shape];
            int gap = WidestGap, next = Enumerable.Range(1, shape.Length - 1).First(i => shape[i].Depth - shape[i - 1].Depth == gap);
            int depth = (shape[next - 1].Depth + shape[next].Depth) / 2;
            SetPoints([.. shape[..next], (depth, (int)Math.Round(Now.Of(depth / 100.0) * 100)), .. shape[next..]]);
        }
    }

    public void StartAgain() => Change(edits => edits.SetController(_ => ControllerSettings.Standard));

    protected override void OnRefresh()
    {
        string?[] targets = [.. Selected.Select(TargetOf).Distinct().Take(2)];
        Target.Show([NotOnIt, .. ControllerTargets.Names], !CanSetTarget || targets.Length != 1 ? null : targets[0] ?? NotOnIt);
        Part.Show(Parts, Parts[_part]);
        Curve.Show([.. ControllerCurve.Names.Select(Capital)], Capital(Now.Name));
        IReadOnlyList<(int Depth, int Output)> points = IsCustom ? Now.Shape : [];
        while (Points.Count > points.Count)
        {
            Points.RemoveAt(Points.Count - 1);
        }

        while (Points.Count < points.Count)
        {
            Points.Add(new CurvePointRow(Points.Count, ChangePoint));
        }

        for (int i = 0; i < points.Count; i++)
        {
            Points[i].Show(points[i], isEnd: i == 0 || i == points.Count - 1, canRemove: points.Count > ControllerCurve.MinPoints && i > 0 && i < points.Count - 1,
                i == 0 ? $"Starts at {Depth(0)} mm" : i == points.Count - 1 ? "At the bottom" : $"About {Depth(points[i].Depth)} mm down");
        }
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private string? TargetOf(byte key) => Edits?.Document.Remap?.TryGet(Keys.Label(key), out string? sends) == true && ControllerTargets.IsTarget(sends!) ? sends : null;

    private ControllerSettings WithStick(ControllerSettings all, StickSettings stick) => _part == 1 ? all with { RightStick = stick } : all with { LeftStick = stick };

    private void SetStick(StickSettings stick)
    {
        if (IsStick)
        {
            Change(edits => edits.SetController(all => WithStick(all, stick)));
        }
    }

    private void SetCurve(ControllerCurve curve) => Change(edits => edits.SetController(all => _part switch
    {
        2 => all with { LeftTrigger = curve },
        3 => all with { RightTrigger = curve },
        _ => WithStick(all, Stick with { Curve = curve }),
    }));

    private void SetPoints(IReadOnlyList<(int, int)> points) => SetCurve(new ControllerCurve(ControllerCurve.Custom, points));

    private void ChangePoint(int index, (int Depth, int Output)? point)
    {
        if (IsCustom && index < Now.Shape.Count)
        {
            (int, int)[] shape = [.. Now.Shape];
            SetPoints([.. shape[..index], .. point is { } changed ? [changed] : ((int, int)[])[], .. shape[(index + 1)..]]);
        }
    }
}

/// <summary>One point of a custom curve, in percent.</summary>
public sealed class CurvePointRow(int index, Action<int, (int Depth, int Output)?> change) : ObservableObject
{
    private bool _isShowing;
    private (int Depth, int Output) _point;

    public double Depth
    {
        get => _point.Depth;
        set => Change(value, _point.Depth, number => (number, _point.Output));
    }

    public double Output
    {
        get => _point.Output;
        set => Change(value, _point.Output, number => (_point.Depth, number));
    }

    /// <summary>The first point stays at 0 %, and the last one at 100 %.</summary>
    public bool CanMove { get; private set; }

    public bool CanRemove { get; private set; }

    /// <summary>Where this point is on the key.</summary>
    public string Where { get; private set; } = "";

    public string DepthId => $"PointDepth{index + 1}";

    public string OutputId => $"PointOutput{index + 1}";

    public string RemoveId => $"PointRemove{index + 1}";

    public string DepthName => $"Point {index + 1}, pressed (%)";

    public string OutputName => $"Point {index + 1}, sent (%)";

    public string RemoveName => $"Remove point {index + 1}";

    public void Remove() => change(index, null);

    internal void Show((int Depth, int Output) point, bool isEnd, bool canRemove, string where)
    {
        (_isShowing, _point, CanMove, CanRemove, Where) = (true, point, !isEnd, canRemove, where);
        OnPropertyChanged(string.Empty);
        _isShowing = false;
    }

    private void Change(double value, int shown, Func<int, (int, int)> with)
    {
        if (_isShowing || value.Equals(shown))
        {
            return;
        }

        change(index, double.IsNaN(value) ? _point : with((int)Math.Round(value)));
    }
}
