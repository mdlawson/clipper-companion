namespace Tombo.Formats;

/// <summary>The words for the controller settings of a profile.</summary>
public static class ControllerDescriptions
{
    public static IReadOnlyList<Detail> Of(ControllerSettings settings) =>
    [
        new("Left stick", Words(settings.LeftStick)), new("Right stick", Words(settings.RightStick)),
        new("Left trigger", Words(settings.LeftTrigger)), new("Right trigger", Words(settings.RightTrigger)),
    ];

    private static string Words(StickSettings stick) =>
        $"{Words(stick.Curve)}, {(stick.IsSquare ? "full corners" : "round")}, {(stick.DeeperWins ? "the deeper of two opposite keys wins" : "opposite keys cancel out")}"
        + (stick.Diagonal is { } angle ? $", diagonals at {angle}°" : "");

    private static string Words(ControllerCurve curve) => ProfileDescriptions.Capital(curve.Name)
        + (curve.Points is { } points ? $" ({string.Join(", ", points.Select(point => $"{point.Depth} % sends {point.Output} %"))})" : "");
}
