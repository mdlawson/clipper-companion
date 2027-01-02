namespace Tombo.Formats;

/// <summary>What the keyboard sends as a controller, worked out from how far its keys are pressed. Triggers go from 0 to 1, and sticks from -1 to 1, with up and right positive.</summary>
public sealed record ControllerOutput(double LeftTrigger, double RightTrigger, double LeftX, double LeftY, double RightX, double RightY, IReadOnlyList<string> Buttons)
{
    /// <param name="keys">What each pressed key is, and how far it is between its press distance and the bottom, from 0 to 1.</param>
    public static ControllerOutput Of(ControllerSettings settings, IEnumerable<(string Target, double Depth)> keys)
    {
        var depths = new Dictionary<int, double>();
        foreach ((string target, double depth) in keys)
        {
            if (ControllerTargets.NumberOf(target) is { } number)
            {
                depths[number] = Math.Max(depths.GetValueOrDefault(number), Math.Clamp(depth, 0, 1));
            }
        }

        (double leftX, double leftY) = Stick(settings.LeftStick, ControllerTargets.FirstStick);
        (double rightX, double rightY) = Stick(settings.RightStick, ControllerTargets.FirstStick + 4);
        return new ControllerOutput(
            settings.LeftTrigger.Of(depths.GetValueOrDefault(ControllerTargets.FirstTrigger)), settings.RightTrigger.Of(depths.GetValueOrDefault(ControllerTargets.FirstTrigger + 1)),
            leftX, leftY, rightX, rightY,
            [.. depths.Keys.Order().Select(number => ControllerTargets.Names[number]).Where(name => !ControllerTargets.IsAnalog(name))]);

        (double X, double Y) Stick(StickSettings stick, int first)
        {
            double Axis(int less, int more)
            {
                double down = stick.Curve.Of(depths.GetValueOrDefault(less)), up = stick.Curve.Of(depths.GetValueOrDefault(more));
                return !stick.DeeperWins ? up - down : up >= down ? up : -down;
            }

            double x = Axis(first, first + 1), y = Axis(first + 3, first + 2);
            if (x != 0 && y != 0 && stick.Diagonal is { } angle)
            {
                double radians = angle * Math.PI / 180;
                (x, y) = (x * Math.Cos(radians), y * Math.Sin(radians));
            }

            double length = Math.Sqrt((x * x) + (y * y));
            return stick.IsSquare || length <= 1 ? (x, y) : (x / length, y / length);
        }
    }
}
