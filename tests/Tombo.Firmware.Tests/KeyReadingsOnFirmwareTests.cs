using Tombo.Core;
using Tombo.Formats;

namespace Tombo.Firmware.Tests;

/// <summary>The app's own way to follow the keys, against the firmware. What it can't show is how fast a real keyboard is.</summary>
public class KeyReadingsOnFirmwareTests
{
    private const byte A = 4;
    private const int Messages = 24;

    [FirmwareFact]
    public void DepthsAreRightAndNothingIsStored()
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        emulator.Calibrate();
        emulator.StoreCalibration();
        byte[] before = emulator.Stored();
        foreach (byte tenths in (byte[])[2, 5, 10, 15, 20, 25, 30, 35, 38])
        {
            emulator.SetDepth(A, emulator.SignalAt(A, tenths));
            Dictionary<byte, double> depths = Follow(keyboard);
            Assert.Equal(tenths / 10.0, depths[A], 0.15);
            Assert.All(depths.Where(key => key.Key != A), key => Assert.Equal(0, key.Value, 0.01));
            Assert.Empty(KeyboardModel.Clipper.Iso.Keys.Except(depths.Keys));
        }

        emulator.SetDepth(A, 0);
        Assert.Null(emulator.NextReading()); // it has stopped
        Assert.Equal((byte)1, emulator.Mode);
        Assert.NotEmpty(emulator.Press(A));
        Assert.NotEmpty(emulator.Release(A));
        emulator.StoreSettings();
        Assert.False(emulator.RestartsByItself());
        Assert.Equal(before, emulator.Stored());
    }

    /// <summary>The app was ended by force, or the cable was pulled.</summary>
    [FirmwareFact]
    public void WhatWasLeftOnEndsWithTheAppOrAnUnplugging()
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        emulator.Calibrate();
        emulator.StoreCalibration();
        byte[] before = emulator.Stored();
        Assert.False(KeyReadings.EndLeftover(keyboard));
        foreach (bool isUnplugged in (bool[])[false, true])
        {
            byte[] start = new byte[64];
            (start[1], start[3], start[4], start[14]) = (1, 4, 0x17, 1);
            emulator.Send(start);
            Assert.NotNull(emulator.NextReading());
            if (isUnplugged)
            {
                emulator.Replug();
            }
            else
            {
                Assert.True(KeyReadings.EndLeftover(keyboard));
            }

            Assert.Null(emulator.NextReading());
            Assert.NotEmpty(emulator.Press(A));
            Assert.NotEmpty(emulator.Release(A));
            Assert.Equal(before, emulator.Stored());
        }
    }

    private static Dictionary<byte, double> Follow(FirmwareKeyboard keyboard)
    {
        var depths = new Dictionary<byte, double>();
        using var stop = new CancellationTokenSource();
        int count = 0;
        KeyReadings.Run(keyboard, () => [], (key, depth) =>
        {
            depths[key] = depth;
            if (++count == Messages * 10)
            {
                stop.Cancel();
            }
        }, stop.Token);
        return depths;
    }
}
