using Tombo.Core;
using Windows.Gaming.Input;

namespace Tombo;

/// <summary>
/// Reads the keyboard as Windows shows it while it is an Xbox controller. Only what every game can read as well: nothing is sent.
/// It worked with a real Clipper on 2 January 2027.
/// </summary>
internal sealed class GamepadReader : IControllerReader
{
    private const ushort Corsair = 0x1b1c;

    public IReadOnlyList<double>? Read()
    {
        foreach (RawGameController controller in RawGameController.RawGameControllers)
        {
            if (controller.HardwareVendorId == Corsair && Gamepad.FromGameController(controller) is { } gamepad)
            {
                GamepadReading now = gamepad.GetCurrentReading();
                return [now.LeftTrigger, now.RightTrigger, .. ((double[])[now.LeftThumbstickX, now.LeftThumbstickY, now.RightThumbstickX, now.RightThumbstickY]).Select(value => Math.Max(0, value))];
            }
        }

        return null;
    }
}
