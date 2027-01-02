using Tombo.Formats;

namespace Tombo.Core.Simulation;

/// <summary>Made-up presses for the live view, while the simulated keyboard is an Xbox controller. Each part of it moves at its own speed.</summary>
public sealed class SimulatedController(SimulatedKeyboard keyboard, Func<TimeSpan>? clock = null) : IControllerReader
{
    private readonly Func<TimeSpan> _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));

    public IReadOnlyList<double>? Read()
    {
        if (!keyboard.IsConnected || keyboard.Properties.GetValueOrDefault((ushort)282) is not [var value, ..] || (value & 3) != 1)
        {
            return null;
        }

        double seconds = _clock().TotalSeconds;
        return [.. ControllerTargets.Independent.Select((_, i) =>
            KeyTravel.ToController(1.9 * (1 - Math.Cos(2 * Math.PI * seconds / (1.5 + (0.4 * i)))), ProfileEdits.ShortestPress))];
    }
}
