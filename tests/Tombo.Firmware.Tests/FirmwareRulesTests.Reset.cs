namespace Tombo.Firmware.Tests;

/// <summary>The reset with the keyboard's own keys: plugging it in while Esc is held. It is the way back when USB fails with the controller on.</summary>
public sealed partial class FirmwareRulesTests
{
    private const int Esc = 41, KeyA = 4, KeyB = 5, KeyS = 22;

    [FirmwareTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1 + 4 + 8)]
    public void TheControllerStaysOnAfterUnpluggingUntilAReset(uint value)
    {
        int usual = TurnControllerOn(value);
        Assert.InRange(_keyboard.PlugInHolding(), 0, 100);
        Assert.Equal((value, usual + 1), (ControllerNow(), _keyboard.UsbInterfaces().Count));
        foreach (int[] others in (int[][])[[KeyA], [Esc, KeyA]])
        {
            _keyboard.PlugInHolding(others);
            Assert.Equal(value, ControllerNow()); // only Esc on its own counts
        }

        Assert.InRange(_keyboard.PlugInHolding(Esc), 1000, 2000); // the time without what the sensors need
        Assert.Equal((0u, usual), (ControllerNow(), _keyboard.UsbInterfaces().Count));
        _keyboard.PlugInHolding();
        Assert.Equal((0u, usual), (ControllerNow(), _keyboard.UsbInterfaces().Count));
        Assert.Empty(_keyboard.TakeWarnings());
    }

    [FirmwareFact]
    public void AResetBringsBackTheFactorysProfilesAndKeepsTheCalibration()
    {
        LoadController([(KeyA, 0)], options: []);
        _keyboard.StoreCalibration();
        byte[] calibration = _keyboard.StoredCalibration();
        Assert.Contains(calibration, value => value is not (0 or 0xff));
        TurnControllerOn(1);
        _keyboard.PlugInHolding();
        Assert.NotEqual(_factory[_profile], _keyboard.Files()[_profile]);
        Assert.Empty(_keyboard.Press(KeyA)); // it belongs to the controller
        _keyboard.PlugInHolding(Esc);
        Dictionary<ushort, byte[]> files = _keyboard.Files();
        Assert.Equal(_factory.Keys.Order(), files.Keys.Order());
        Assert.All(_factory, file => Assert.Equal(file.Value, files[file.Key]));
        Assert.Equal(calibration, _keyboard.StoredCalibration());
        Assert.NotEmpty(_keyboard.Press(KeyA));
    }

    /// <summary>Never hold these three while plugging in: no way is known to get the calibration from the factory back.</summary>
    [FirmwareFact]
    public void HoldingCLAndRWhilePluggingInReplacesTheCalibration()
    {
        _keyboard.PlugInHolding();
        _keyboard.StoreCalibration();
        byte[] calibration = _keyboard.StoredCalibration();
        _keyboard.PlugInHolding(6, 15); // C and L alone do nothing
        Assert.Equal(calibration, _keyboard.StoredCalibration());
        _keyboard.PlugInHolding(6, 15, 21);
        Assert.NotEqual(calibration, _keyboard.StoredCalibration());
    }

    /// <summary>In BIOS mode Esc only leaves that mode, so the controller needs Esc a second time.</summary>
    [FirmwareFact]
    public void InBiosModeAResetNeedsEscTwice()
    {
        TurnControllerOn(1);
        _keyboard.PlugInHolding(KeyB, KeyS);
        _keyboard.StoreSettings();
        _keyboard.PlugInHolding();
        Assert.Equal(0xa0, _keyboard.Mode);
        _keyboard.PlugInHolding(Esc);
        _keyboard.StoreSettings();
        Assert.Equal((1, 1u), (_keyboard.Mode, ControllerNow()));
        _keyboard.PlugInHolding(Esc);
        Assert.Equal((1, 0u), (_keyboard.Mode, ControllerNow()));
    }

    /// <summary>Settings are stored in turn in several places, and an older one must not come back.</summary>
    [FirmwareFact]
    public void AResetWorksWhereverTheSettingsAreStored()
    {
        for (int saves = 0; saves < 16; saves++)
        {
            Renew();
            TurnControllerOn(1);
            for (int i = 0; i < saves; i++)
            {
                Start();
                Assert.Equal(0, SetProperty(69, (uint)((i + 1) % 2)));
                _keyboard.StoreSettings();
            }

            _keyboard.PlugInHolding(Esc);
            Assert.Equal((saves, 0u), (saves, ControllerNow()));
            for (int i = 0; i < 16; i++)
            {
                Start();
                Assert.Equal(0, SetProperty(69, (uint)((i + 1) % 2)));
                _keyboard.StoreSettings();
                _keyboard.PlugInHolding();
                Assert.Equal((saves, i, 0u), (saves, i, ControllerNow()));
            }
        }
    }

    /// <summary>Unplugged too early, at every change of the storage. Doing the reset again always helps.</summary>
    [FirmwareFact]
    public void AResetThatWasCutOffCanBeDoneAgain()
    {
        bool isDone = false;
        int steps = 0;
        for (; !isDone && steps < 1000; steps++)
        {
            Renew();
            TurnControllerOn(1);
            _keyboard.StepsUntilPowerCut = steps;
            try
            {
                _keyboard.PlugInHolding(Esc);
                isDone = true;
            }
            catch (FirmwareCrashedException)
            {
            }

            _keyboard.StepsUntilPowerCut = null;
            _keyboard.PlugInHolding(Esc);
            Assert.Equal((steps, 0u), (steps, ControllerNow()));
            Assert.All(_factory, file => Assert.Equal(file.Value, _keyboard.Files()[file.Key]));
        }

        Assert.True(isDone);
        Assert.InRange(steps, 20, 999);
    }

    /// <summary>Turns it on and lets the keyboard restart. Returns how many USB interfaces it had before.</summary>
    private int TurnControllerOn(uint value)
    {
        _keyboard.PlugInHolding(); // reads its stored settings
        Start();
        int usual = _keyboard.UsbInterfaces().Count;
        Assert.Equal(0, SetProperty(ControllerSwitch, value));
        Assert.True(_keyboard.RestartsByItself());
        return usual;
    }

    private uint ControllerNow()
    {
        Start();
        return BitConverter.ToUInt32(Do(Get, U16(ControllerSwitch)), 5);
    }
}
