using Tombo.Formats;

namespace Tombo.Firmware.Tests;

/// <summary>The keyboard as a game controller, and when a key counts as pressed. The last two compare the app's picture of it with the firmware.</summary>
public sealed partial class FirmwareRulesTests
{
    private const ushort ControllerSwitch = 282;

    [FirmwareFact]
    public void TheControllerIsOneMoreUsbInterface()
    {
        Start(); // no program has to control the keyboard
        int usual = _keyboard.UsbInterfaces().Count;
        Assert.Equal(0, SetProperty(ControllerSwitch, 1));
        Assert.Equal((0xff, 0x5d, 1), Assert.Single(_keyboard.UsbInterfaces(), one => one.Class == 0xff)); // as an Xbox 360 controller has it
        Assert.Equal(usual + 1, _keyboard.UsbInterfaces().Count);
        Assert.Equal(0, SetProperty(ControllerSwitch, 2));
        Assert.Equal(usual + 1, _keyboard.UsbInterfaces().Count);
        Assert.DoesNotContain(_keyboard.UsbInterfaces(), one => one.Class == 0xff);
        Assert.Equal(0, SetProperty(ControllerSwitch, 0));
        Assert.Equal(usual, _keyboard.UsbInterfaces().Count);
        Assert.Equal(0, SetProperty(ControllerSwitch, 15));
        Assert.NotEqual(0, SetProperty(ControllerSwitch, 16));
    }

    /// <summary>The app finds the keyboard by this number. It missed it on a real keyboard once, which then could not be turned back.</summary>
    [FirmwareFact]
    public void AnXboxControllerHasAnotherProductNumberThatTheAppKnows()
    {
        Start();
        var numbers = new List<int>();
        foreach (uint value in (uint[])[0, 1, 2, 5, 9, 13, 6, 10, 14])
        {
            Assert.Equal(0, SetProperty(ControllerSwitch, value));
            numbers.Add(_keyboard.UsbProduct());
        }

        Assert.Equal([0x2b31, 0x2b53, 0x2b31, 0x2b53, 0x2b53, 0x2b53, 0x2b31, 0x2b31, 0x2b31], numbers);
        Assert.Equal([0x2b31, 0x2b53], KeyboardModel.Clipper.ProductIds);
    }

    [FirmwareFact]
    public void ControllerOptionsHaveLimits()
    {
        Start(mode: 2);
        foreach ((int id, uint most) in (ReadOnlySpan<(int, uint)>)
            [(126, 5), (127, 5), (128, 5), (129, 5), (283, 1), (284, 90), (285, 1), (286, 1), (287, 1), (288, 90), (289, 1), (290, 1)])
        {
            Assert.Equal((id, 0), (id, SetProperty((ushort)id, most)));
            Assert.NotEqual((id, 0), (id, SetProperty((ushort)id, most + 1)));
        }
    }

    /// <summary>Key 4 is on the controller, and key 30 is not.</summary>
    [FirmwareTheory]
    [InlineData(0, true, true)]
    [InlineData(1, false, false)]
    [InlineData(1 + 4, true, false)]
    [InlineData(1 + 8, false, true)]
    [InlineData(1 + 4 + 8, true, true)]
    [InlineData(2, false, false)]
    public void WhichKeysTypeIsPartOfTheSwitch(uint value, bool controllerKeyTypes, bool otherKeyTypes)
    {
        LoadController([(4, 0)], options: []);
        Assert.Equal(0, SetProperty(ControllerSwitch, value));
        Assert.Equal(controllerKeyTypes, _keyboard.Press(4).Count > 0);
        _keyboard.Release(4);
        Assert.Equal(otherKeyTypes, _keyboard.Press(30).Count > 0);
        _keyboard.Release(30);
    }

    [FirmwareFact]
    public void TriggersFollowTheDepthOfAKeyThatIsDown()
    {
        LoadController([(4, 8), (22, 9)], options: [(127, 3)], curves: [0, 0, 1, 2, 3, 0, 0, 50, 10, 100, 100], alsoOptions: [(126, 0)]);
        SetProperty(ControllerSwitch, 1);
        _keyboard.SetDepth(4, 1);
        Assert.Equal(0, _keyboard.Controller().LeftTrigger); // not down yet
        _keyboard.Press(4);
        _keyboard.Press(22);
        double start = _keyboard.SignalAt(4, 20);
        Assert.Equal((0, 0), Triggers(start)); // 2.0 mm, where it counts as pressed
        Assert.Equal((13, 61), Triggers(start + (0.251 * (1 - start)))); // 5 %, and 24 %: two thirds of the way from 18 to 28. It only counts in whole percent
        Assert.Equal((255, 255), Triggers(1));
        _keyboard.Release(4);
        Assert.Equal(0, _keyboard.Controller().LeftTrigger);

        (int, int) Triggers(double signal)
        {
            _keyboard.SetDepth(4, signal);
            _keyboard.SetDepth(22, signal);
            var report = _keyboard.Controller();
            return (Near(report.LeftTrigger, 13), Near(report.RightTrigger, 61));
        }

        static int Near(int value, int expected) => Math.Abs(value - expected) <= 1 ? expected : value;
    }

    /// <summary>The percentages of a curve follow the sensor. So half of what is sent comes close to the bottom, and the app says where.</summary>
    [FirmwareFact]
    public void HalfOfATriggerIsNearTheBottom()
    {
        LoadController([(4, 8)], options: []); // pressed at 2.0 mm
        SetProperty(ControllerSwitch, 1);
        _keyboard.SetDepth(4, 1);
        _keyboard.Press(4);
        double found = Enumerable.Range(20, 19).First(tenths =>
        {
            _keyboard.SetDepth(4, _keyboard.SignalAt(4, (byte)tenths));
            return _keyboard.Controller().LeftTrigger >= 128;
        }) / 10.0;
        Assert.InRange(found, 3.5, 3.8); // the first tenth after it
        Assert.Equal(3.64, KeyTravel.FromController(0.5, 2), 0.01);
        Assert.Equal(3.47, KeyTravel.FromController(0.5, ProfileEdits.ShortestPress), 0.01);
    }

    /// <summary>While the controller is off, both the key and its action press the letter. The report has one bit for each key, so it is typed once and let go.</summary>
    [FirmwareFact]
    public void AControllerKeyTypesItsLetterOnceWhileTheControllerIsOff()
    {
        LoadController([(4, 8)], options: []);
        byte[] atRest = _keyboard.KeyReport();
        Assert.Equal([("down", 4), ("down", 4)], _keyboard.Press(4));
        byte[] pressed = _keyboard.KeyReport();
        Assert.Equal(1, pressed.Zip(atRest).Sum(pair => int.PopCount(pair.First ^ pair.Second)));
        _keyboard.Release(4);
        Assert.Equal(atRest, _keyboard.KeyReport());
        LoadController([], options: []);
        _keyboard.Press(4);
        Assert.Equal(pressed, _keyboard.KeyReport()); // the same as a usual key
    }

    /// <summary>A controller without keys costs nothing: it is at rest, and sends only what has changed.</summary>
    [FirmwareTheory]
    [InlineData(4, 4)]
    [InlineData(7, 1)]
    public void AControllerLeavesTheTimingOfTheKeyboardAlone(uint rate, byte interval)
    {
        Start();
        Assert.Equal(0, SetProperty(1, rate)); // 1000 and 8000 Hz
        IReadOnlyList<byte> usual = _keyboard.UsbIntervals();
        Assert.Contains(interval, usual);
        Assert.Equal(0, SetProperty(ControllerSwitch, 13));
        Assert.Equal(usual, _keyboard.UsbIntervals().Take(usual.Count));
    }

    [FirmwareFact]
    public void TheAppWorksOutTheSameSticks()
    {
        foreach (ControllerSettings settings in (ControllerSettings[])
        [
            ControllerSettings.Standard,
            Sticks(new StickSettings(ControllerCurve.Linear, IsSquare: true, DeeperWins: true)),
            Sticks(new StickSettings(new ControllerCurve("slow start"), Diagonal: 30)),
            Sticks(new StickSettings(new ControllerCurve("s-shaped"), IsSquare: true, Diagonal: 60)),
            Sticks(new StickSettings(new ControllerCurve("fast start"))),
        ])
        {
            LoadController([(4, 16), (5, 17), (6, 18), (7, 19), (8, 20), (9, 21), (10, 22), (11, 23), (12, 0), (13, 24)], [.. OptionsOf(settings)]);
            SetProperty(ControllerSwitch, 1);
            double start = _keyboard.SignalAt(4, 20);
            byte[] keys = [4, 5, 6, 7, 8, 9, 10, 11, 12, 13];
            Array.ForEach(keys, key => _keyboard.Press(key));
            foreach (double[] depths in (double[][])[[0, 1, 1, 0, 0.3, 0, 0.5, 0], [0.6, 0.3, 0, 0, 1, 1, 0, 0.8], [0.5, 0, 0, 0.5, 0, 0.1, 0.9, 0], [1, 0, 0.2, 0.4, 0, 0, 0, 0]])
            {
                for (int i = 0; i < depths.Length; i++)
                {
                    _keyboard.SetDepth(keys[i], start + (depths[i] * (1 - start)));
                }

                var sent = _keyboard.Controller();
                ControllerOutput expected = ControllerOutput.Of(settings, depths.Select((depth, i) => (ControllerTargets.Names[16 + i], depth)));
                foreach ((short is_, double should) in (ReadOnlySpan<(short, double)>)[(sent.LeftX, expected.LeftX), (sent.LeftY, expected.LeftY), (sent.RightX, expected.RightX), (sent.RightY, expected.RightY)])
                {
                    Assert.InRange(is_ / 32767.0, should - 0.04, should + 0.04);
                }
            }

            Array.ForEach(keys, key => _keyboard.Release(key));
        }

        static ControllerSettings Sticks(StickSettings stick) => ControllerSettings.Standard with { LeftStick = stick, RightStick = stick with { IsSquare = !stick.IsSquare } };
    }

    /// <summary>Random movements, for every kind of switch.</summary>
    [FirmwareTheory]
    [InlineData(4, 0)]
    [InlineData(40, 1)]
    [InlineData(44, 2)]
    public void TheAppWorksOutTheSamePresses(byte key, int kind)
    {
        LoadController([], []);
        Assert.Equal(kind, _keyboard.KindOf(key));
        var random = new Random(key);
        double[] signals = [.. Enumerable.Range(0, 39).Select(tenths => tenths < 2 ? 0 : _keyboard.SignalAt(key, (byte)tenths))];
        var plain = new KeyPressModel(new KeyPressSettings(2.0));
        Assert.Equal(2.0, _keyboard.Distances(key).Press / 10.0);
        Compare(plain, "2.0 mm");
        for (int i = 0; i < 40; i++)
        {
            (bool isContinuous, int start, int press, int release) = (random.Next(2) == 0, random.Next(2, 39), random.Next(1, 20), random.Next(1, 20));
            _keyboard.SetRapidTrigger(key, isContinuous, start, press, release);
            Compare(new KeyPressModel(new KeyPressSettings(start / 10.0, new RapidTriggerSettings(press / 10.0, release / 10.0, isContinuous))), $"{isContinuous} {start} {press} {release}");
        }

        void Compare(KeyPressModel model, string settings)
        {
            string path = settings + ":";
            for (int step = 0; step < 60; step++)
            {
                int tenths = random.Next(4) == 0 ? 0 : random.Next(39);
                path += $" {tenths}";
                _keyboard.SetDepth(key, tenths < 2 ? 0 : signals[tenths] + 0.0005); // just past that point
                model.Move(tenths < 2 ? 0 : (tenths / 10.0) + 0.01);
                bool isDown = _keyboard.Scan(key);
                Assert.True(isDown == model.IsDown, $"{path}: the firmware says {(isDown ? "down" : "up")}");
            }
        }
    }

    /// <summary>The two keys of a FlashTap pair, pressed and let go in every order.</summary>
    [FirmwareTheory]
    [InlineData(0, "neutral")]
    [InlineData(1, "last")]
    [InlineData(2, "first")]
    public void TheAppWorksOutTheSamePairs(int number, string mode)
    {
        LoadController([], [(251, 1), (252, number), (254, 4), (255, 7)]);
        var pair = new KeyPairModel(mode);
        var random = new Random(number);
        bool first = false, second = false;
        string path = mode;
        for (int i = 0; i < 60; i++)
        {
            bool isFirst = random.Next(2) == 0, isDown = !(isFirst ? first : second);
            (first, second) = isFirst ? (isDown, second) : (first, isDown);
            path += $" {(isFirst ? "A" : "D")}{(isDown ? "+" : "-")}";
            _ = isDown ? _keyboard.Press(isFirst ? 4 : 7) : _keyboard.Release(isFirst ? 4 : 7);
            Assert.Equal((path, _keyboard.IsDown(4), _keyboard.IsDown(7)), (path, pair.Of(first, second).First, pair.Of(first, second).Second));
        }
    }

    [FirmwareTheory]
    [InlineData(4, 0)]
    [InlineData(40, 1)]
    [InlineData(44, 2)]
    public void TheAppTurnsSignalsIntoAboutTheRightDistance(byte key, int kind)
    {
        LoadController([], []);
        Assert.Equal(kind, _keyboard.KindOf(key));
        double allowed = kind == 0 ? 0.12 : 0.3;
        for (byte tenths = 2; tenths <= 38; tenths++)
        {
            Assert.InRange(KeyTravel.Millimetres(_keyboard.SignalAt(key, tenths)), (tenths / 10.0) - allowed, (tenths / 10.0) + allowed);
        }
    }

    private static IEnumerable<(int Id, int Value)> OptionsOf(ControllerSettings settings)
    {
        string[] curves = ["custom", "slow start", "linear", "s-shaped", "fast start"];
        foreach ((int curve, int first, StickSettings stick) in ((int, int, StickSettings)[])[(128, 283, settings.LeftStick), (129, 287, settings.RightStick)])
        {
            yield return (curve, Array.IndexOf(curves, stick.Curve.Name));
            yield return (first, stick.Diagonal is null ? 0 : 1);
            yield return (first + 1, stick.Diagonal ?? 45);
            yield return (first + 2, stick.IsSquare ? 1 : 0);
            yield return (first + 3, stick.DeeperWins ? 1 : 0);
        }
    }

    private void LoadController((byte Key, byte Target)[] keys, (int Id, int Value)[] options, byte[]? curves = null, (int Id, int Value)[]? alsoOptions = null)
    {
        Renew();
        Start(mode: 2);
        _keyboard.Calibrate();
        var map = new List<byte> { 0x75, 0, 0, 0 };
        foreach ((int i, (byte key, byte target)) in keys.Index())
        {
            Write(30301 + i, [0x6e, 7, 5, 0, 0, 0, 0, 0, target, 0]);
            map.AddRange([key, 1, 0, 0, .. U16(30301 + i), 0x41, 0, 0, 0, 0, 0]);
        }

        byte[] before = _factory[Options];
        (int Id, int Value)[] added = [.. options, .. alsoOptions ?? []];
        byte[][] kept = [.. before[4..].Chunk(6).Where(entry => !added.Any(option => option.Id == U16(entry, 0)))];
        Write(30350, [.. before[..2], .. U16(kept.Length + added.Length), .. kept.SelectMany(entry => entry), .. added.SelectMany(option => (byte[])[.. U16(option.Id), (byte)option.Value, 0, 0, 0])]);
        byte[] profile = [.. _contents];
        U16(30350).CopyTo(profile, 8);
        if (keys.Length > 0)
        {
            Write(30300, [.. map]);
            U16(30300).CopyTo(profile, 6);
        }

        if (curves is not null)
        {
            Write(30351, curves);
            U16(30351).CopyTo(profile, 20);
        }

        Write(_profile, profile);
        SetMode(1);
        Assert.Empty(_keyboard.TakeWarnings());
    }
}
