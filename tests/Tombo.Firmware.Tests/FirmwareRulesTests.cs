using System.Text;

namespace Tombo.Firmware.Tests;

/// <summary>
/// Checks each rule of docs/firmware.md against the firmware itself, without any of the app's code. The app and the simulated keyboard
/// rely on these rules.
/// </summary>
public sealed partial class FirmwareRulesTests : IDisposable
{
    private const byte Set = 1, Get = 2, Close = 5, BeginWrite = 6, WriteMore = 7, ReadMore = 8, Describe = 9, Create = 11, Delete = 12, Open = 13, Ping = 18, Session = 27;
    private const ushort List = 15, New = 30000;

    private static readonly byte[] AllKeys = [.. Enumerable.Range(4, 53).Select(i => (byte)i), 57, 101, 105, 106, 107, 108, 109, 110, 111, 122];

    private readonly Dictionary<ushort, byte[]> _factory;
    private readonly ushort _profile;
    private readonly byte[] _contents;
    private FirmwareEmulator _keyboard = new();
    private byte _session;

    public FirmwareRulesTests()
    {
        _factory = _keyboard.Files();
        _profile = U16(_factory[List], 4);
        _contents = _factory[_profile];
    }

    private ushort Lighting => U16(_contents, 12);

    private ushort Options => U16(_contents, 8);

    private ushort Press => U16(_contents, 24);

    private ushort RapidTrigger => U16(_contents, 33 + U16(_contents, 30) + 4);

    public void Dispose() => _keyboard.Dispose();

    [FirmwareFact]
    public void ACommandNeedsASession()
    {
        Assert.Equal(15, Send(Get, U16(62)).Error);
        Assert.Equal((0, 0), Send(Get, U16(Ping)));
        Start();
        byte old = _session;
        Assert.Equal((0, 0), Send(Ping));
        Assert.Equal((0, 0), Stop());
        _session = old;
        Assert.Equal(15, Send(Get, U16(3)).Error);
        Assert.Equal((0, 0), Send(Session, 2, 0, 0, 0, 0, old)); // stopping again is accepted
        _session = 0;
        Assert.Equal(15, Send(Session, 2, 0, 0, 0, 0, old).Error);
    }

    [FirmwareFact]
    public void AnIdleSessionEndsAndTheModeGoesBack()
    {
        Start(mode: 2);
        _keyboard.Wait(119);
        Do(Ping);
        _keyboard.Wait(119);
        Assert.Equal(2, _keyboard.Mode);
        Do(Get, U16(3));
        _keyboard.Wait(122);
        Assert.Equal(1, _keyboard.Mode);
        Assert.Equal(15, Send(Get, U16(3)).Error);
    }

    [FirmwareFact]
    public void AFileLeftOpenBlocksEveryFileUntilItIsUnplugged()
    {
        Start(mode: 2);
        Do(Open, [0, .. U16(_profile)]);
        Assert.Equal((1, 7), Send(Open, [1, .. U16(Options)]));
        Assert.Equal((0, 7), Send(Create, U16(New)));
        Assert.Equal((0, 7), Send(Delete, U16(New)));
        Stop();
        Start();
        Assert.Equal((1, 7), Send(Open, [0, .. U16(_profile)]));
        Assert.Equal((0, 6), Send(Close, 1, 0));
        Assert.Equal((1, 7), Send(Open, [0, .. U16(_profile)]));
        _keyboard.Wait(130);
        Start();
        Assert.Equal((1, 7), Send(Open, [0, .. U16(_profile)]));
        _keyboard.Replug();
        Start();
        Assert.Equal((0, 0), Send(Open, [0, .. U16(_profile)]));
    }

    [FirmwareFact]
    public void CreatingAFileTwiceLeavesAnEmptySecondOne()
    {
        Start(mode: 2);
        Assert.Equal((0, 6), Send(Open, [0, .. U16(New)]));
        Assert.Equal((0, 0), Send(Delete, U16(New)));
        Assert.Equal((0, 6), Send(Delete, U16(List)));
        Write(New, [1, 2, 3]);
        Do(Create, U16(New));
        Send(Close, 1, 0);
        Assert.Equal([1, 2, 3], Read(New));
        Do(Delete, U16(New));
        Assert.Empty(Read(New));
    }

    [FirmwareFact]
    public void ATooLongFileDamagesTheNextOne()
    {
        Start(mode: 2);
        byte[] longest = [.. Enumerable.Repeat((byte)0x61, 4096)], next = [.. Enumerable.Repeat((byte)0xf0, 99)];
        Write(New, longest);
        Write(New + 1, next);
        Assert.Equal(longest, _keyboard.Files()[New]);
        Assert.Empty(_keyboard.TakeWarnings());
        Write(New, [.. Enumerable.Repeat((byte)0x11, 4097)]);
        Assert.NotEqual(next, _keyboard.Files()[New + 1]);
        Assert.NotEmpty(_keyboard.TakeWarnings()); // so the emulator would notice it in the app's tests too
    }

    [FirmwareTheory]
    [InlineData(200, 55, 0)]
    [InlineData(300, 291, 256)]
    [InlineData(0, 0, 0)]
    public void AnUnfinishedWriteGivesNoError(int length, int sent, int kept)
    {
        Start(mode: 2);
        byte[] contents = [.. Enumerable.Repeat((byte)0x71, sent)];
        Do(Open, [0, .. U16(_profile)]);
        Do(BeginWrite, [0, .. BitConverter.GetBytes(length), .. contents.Take(55)]);
        foreach (byte[] part in contents.Skip(55).Chunk(59))
        {
            Do(WriteMore, [0, .. part]);
        }

        Do(Close, 1, 0);
        Assert.Equal(kept == 0 ? _contents : contents[..kept], _keyboard.Files()[_profile]);
    }

    [FirmwareFact]
    public void TwoWritesWithoutClosingAreJoined()
    {
        Start(mode: 2);
        Do(Open, [0, .. U16(_profile)]);
        Do(BeginWrite, [0, 3, 0, 0, 0, 1, 2, 3]);
        Do(BeginWrite, [0, 3, 0, 0, 0, 4, 5, 6]);
        Do(Close, 1, 0);
        Assert.Equal([1, 2, 3, 4, 5, 6], _keyboard.Files()[_profile]);
    }

    [FirmwareFact]
    public void ReadingNeedsADescriptionAndEndsWithStatus2()
    {
        Start(mode: 2);
        Do(Open, [0, .. U16(_profile)]);
        Assert.Equal((0, 2), Send(ReadMore, 0));
        Assert.Equal(0xffff, BitConverter.ToInt32(Do(Describe, 0), 7)); // too late now
        Do(Close, 1, 0);
        Do(Open, [0, .. U16(_profile)]);
        Do(Describe, 0);
        Do(ReadMore, 0);
        Assert.Equal((0, 2), Send(ReadMore, 0));
    }

    /// <summary>It looks for a number behind its table of files too, and takes whatever is in memory there for a file.</summary>
    [FirmwareFact]
    public void SomeNumbersOpenThoughTheyAreNoFiles()
    {
        Start(mode: 2);
        List<int> opened = [];
        foreach (int id in (int[])[28071, .. Enumerable.Range(29500, 1010)])
        {
            if (Send(Open, [0, .. U16(id)]).Status == 0)
            {
                opened.Add(id);
                Do(Close, 1, 0);
            }
        }

        Assert.Equal([28071], opened); // none that the app uses for new files
        Assert.DoesNotContain((ushort)28071, _factory.Keys);
    }

    [FirmwareFact]
    public void AFullStorageRefusesNewFilesAndKeepsTheOthers()
    {
        Start(mode: 2);
        ushort id = New;
        while (Send(Create, U16(id)) == (0, 0))
        {
            Do(Open, [0, .. U16(id)]);
            Do(BeginWrite, [0, 1, 0, 0, 0, 7]);
            Do(Close, 1, 0);
            id++;
        }

        Assert.Equal((0, 6), Send(Create, U16(id)));
        Assert.Equal([0, 0, 0, 0], Do(Get, U16(62))[5..9]);
        Dictionary<ushort, byte[]> files = _keyboard.Files();
        Assert.All(_factory, file => Assert.Equal(file.Value, files[file.Key]));
    }

    [FirmwareFact]
    public void FiveLightingLayersAreTheLimit()
    {
        byte[][] ripple = [Ripple()], ripples = [.. Enumerable.Repeat(Ripple(), 5)];
        Assert.Equal([5, 1, 5, 5, 5, 5], LayersAfterSaving(Still(5), ripple, Still(5), ripples, ripples, Still(5)));
        Assert.True(Crashes(Still(6), ripple, Still(6)));
        Assert.True(Crashes(Still(33)));
        Assert.False(Crashes(Still(32)));
    }

    [FirmwareFact]
    public void ALayerItDoesNotAcceptIsLeftOut()
    {
        byte[] colour = Colour(1);
        foreach (byte[] layer in (byte[][])
        [
            Layer(0x7e20, 0, [colour], speed: 0),
            Layer(0x7e20, 1, [colour]),
            Layer(0x7e20, 1, [], speed: 0),
            Layer(0x7e20, 1, [colour], [124], speed: 0),
            Layer(0x7e20, 1, [colour], [], speed: 0),
            Layer(0x1234, 1, [colour]),
        ])
        {
            Assert.Equal([0], LayersAfterSaving([layer]));
        }

        Assert.Equal([1], LayersAfterSaving(Still(1)));
    }

    [FirmwareTheory]
    [InlineData(0x6500, 0, 0, new[] { 1, 2, 4, 5 })] // horizon
    [InlineData(0x4cb9, 0, 0, new[] { 1, 2, 4, 5 })] // rainbow wave
    [InlineData(0x87ab, 0, 0, new[] { 6, 7 })] // spiral rainbow
    [InlineData(0x2200, 3, 1, new[] { 0 })] // watercolour
    [InlineData(0x2200, 1, 3, new[] { 0 })]
    [InlineData(0xff7b, 1, 2, new[] { 1, 2, 4, 5 })] // colour wave
    [InlineData(0xff7b, 2, 0, new[] { 1, 2, 4, 5 })]
    [InlineData(0xc090, 1, 2, new[] { 0, 4 })] // visor
    [InlineData(0xc090, 2, 0, new[] { 0, 4 })]
    [InlineData(0x7ea0, 1, 2, new[] { 0, 1 })] // rain
    [InlineData(0xa209, 1, 2, new[] { 0 })] // type ripple
    [InlineData(0xf9b1, 1, 2, new[] { 0 })] // type gradient
    [InlineData(0xfaa5, 1, 2, new[] { 0 })] // colour shift
    [InlineData(0x4fad, 1, 2, new[] { 0 })] // colour pulse
    public void EachEffectHasItsDirections(int type, int flags, int colours, int[] directions)
    {
        byte[][] chosen = [.. Enumerable.Range(0, colours).Select(Colour)];
        Assert.Equal(directions, Enumerable.Range(0, 10).Where(direction => LayersAfterSaving([Layer(type, flags, chosen, direction: direction)]) is [1]));
        Assert.Equal([0], LayersAfterSaving([Layer(type, flags, chosen, speed: 0, direction: directions[0])]));
    }

    /// <summary>Not for the effects that need typing: the emulator has no key scanning, so they stay dark.</summary>
    [FirmwareTheory]
    [InlineData(0x6500, 0, 0, 4)] // horizon
    [InlineData(0x4cb9, 0, 0, 4)] // rainbow wave
    [InlineData(0x87ab, 0, 0, 6)] // spiral rainbow
    [InlineData(0x2200, 1, 3, 0)] // watercolour
    [InlineData(0xff7b, 1, 2, 4)] // colour wave
    [InlineData(0xc090, 1, 2, 4)] // visor
    [InlineData(0xfaa5, 1, 2, 0)] // colour shift
    [InlineData(0x4fad, 1, 2, 0)] // colour pulse
    public void AnEffectStaysOnItsKeys(int type, int flags, int colours, int direction)
    {
        byte[] some = [20, 26, 8], still = [4, 5];
        byte[][] chosen = [.. Enumerable.Range(1, colours).Select(Colour)];
        LayersAfterSaving([Layer(type, flags, chosen, some, direction: direction), Layer(0x7e20, 1, [Colour(1)], still, speed: 0)]);
        int colour = _keyboard.Light(4);
        Assert.NotEqual(0, colour);
        var seen = new HashSet<int>();
        for (int i = 0; i < 100; i++)
        {
            _keyboard.Draw(frames: 1);
            seen.Add(_keyboard.Light(20));
            Assert.All(still, key => Assert.Equal(colour, _keyboard.Light(key)));
            Assert.All(AllKeys.Except(some).Except(still), key => Assert.Equal(0, _keyboard.Light(key)));
        }

        Assert.True(seen.Count > 5, $"{seen.Count} colours");
    }

    [FirmwareFact]
    public void WhereLayersOverlapTheFirstOneShows()
    {
        byte[] one = Layer(0x7e20, 1, [Colour(1)], [4, 5], speed: 0), two = Layer(0x7e20, 1, [Colour(2)], [5, 6], speed: 0);
        LayersAfterSaving([one, two]);
        Assert.NotEqual(_keyboard.Light(4), _keyboard.Light(6));
        Assert.Equal(_keyboard.Light(4), _keyboard.Light(5));
        LayersAfterSaving([two, one]);
        Assert.Equal(_keyboard.Light(6), _keyboard.Light(5));
    }

    /// <summary>One profile after the other on the same keyboard, each with up to five layers of any kind that share no key.</summary>
    [FirmwareTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MixedLayersDoNotCrash(int seed)
    {
        var random = new Random(seed);
        (int Type, int Flags, int Colours, int Direction)[] kinds =
        [
            (0x7e20, 1, 1, 0), (0x6500, 0, 0, 4), (0x4cb9, 0, 0, 1), (0x87ab, 0, 0, 7), (0x2200, 3, 1, 0), (0x2200, 1, 3, 0), (0xff7b, 1, 2, 2), (0xff7b, 2, 0, 5), (0xc090, 1, 2, 4),
            (0xc090, 2, 0, 4), (0xa209, 1, 2, 0), (0xa209, 2, 0, 0), (0xf9b1, 1, 2, 0), (0xf9b1, 2, 0, 0), (0xfaa5, 1, 2, 0), (0xfaa5, 2, 0, 0), (0x4fad, 1, 2, 0), (0x4fad, 2, 0, 0),
        ];
        byte[][][] sets =
        [
            .. Enumerable.Range(0, 40).Select(_ =>
            {
                int count = random.Next(1, 6);
                byte[] keys = [.. AllKeys];
                random.Shuffle(keys);
                return Enumerable.Range(0, count).Select(i =>
                {
                    (int type, int flags, int colours, int direction) = kinds[random.Next(kinds.Length)];
                    byte[] own = i == 0 ? [keys[0]] : [.. keys.Skip(1).Where((_, at) => at % count == i)]; // the first has one key only
                    return Layer(type, flags, [.. Enumerable.Range(1, colours).Select(Colour)], own, speed: type == 0x7e20 ? 0 : random.Next(3, 6), direction: direction);
                }).ToArray();
            }),
        ];
        Assert.Equal(sets.Select(set => set.Length), LayersAfterSaving(sets));
        Assert.Empty(_keyboard.TakeWarnings());
    }

    [FirmwareFact]
    public void SixFlashTapPairsAreTheLimit()
    {
        const ushort Pairs = 30400;
        byte[] options = [.. _factory[Options]];
        for (int at = 4; at < options.Length; at += 6)
        {
            options[at + 2] = U16(options, at) == 251 ? (byte)1 : options[at + 2];
        }

        Load(2);
        Assert.Equal([("down", 4)], _keyboard.Press(4));
        Assert.Contains(("up", 4), _keyboard.Press(7));
        Assert.Equal([("down", 10)], _keyboard.Press(10));
        Assert.Contains(("up", 10), _keyboard.Press(13));

        byte[] one = Load(1), six = Load(6), seven = Load(7);
        Assert.Equal(one, six);
        Assert.NotEqual(one, seven);

        byte[] Load(int count)
        {
            Renew();
            Start(mode: 2);
            Write(Options, options);
            Write(Pairs, [0x76, 0, .. U16((ushort)count), .. Enumerable.Range(0, count).SelectMany(i => (byte[])[1, (byte)(4 + (6 * i)), (byte)(7 + (6 * i)), 0, 0xff, 0, 0, 0])]);
            Write(_profile, Named("Test", U16(Pairs)));
            SetMode(1);
            return _keyboard.Read(0x2000b8a2, 20); // what comes after the pairs in memory
        }
    }

    [FirmwareFact]
    public void TheEndOfANameCanCountAsAFile()
    {
        const string Name = "Shooters";
        ushort id = U16(Encoding.ASCII.GetBytes(Name), 6);
        Assert.Equal(29554, id);
        foreach (ushort like in (ushort[])[Press, RapidTrigger])
        {
            Assert.Equal((id, true), Load([]));
            Assert.Equal((0, false), Load([0, 0])); // a fourth reference of 0 prevents it

            (int, bool) Load(byte[] end)
            {
                Renew();
                Start(mode: 2);
                Write(id, _factory[like]);
                Write(_profile, Named(Name, end));
                SetMode(1);
                return (_keyboard.Word(0x2001079a), _keyboard.Read(0x2000bc8c, 2000).Any(value => value != 0)); // sessions 21 and up, which nobody opened
            }
        }
    }

    [FirmwareFact]
    public void KeyCodesInTheActionMapGoUpTo145()
    {
        Assert.Equal(After(4), After(145));
        Assert.NotEqual(After(4), After(146));

        byte[] After(byte key)
        {
            LoadActions(key, Action(0x41));
            return _keyboard.Read(0x2000b581, 126);
        }
    }

    [FirmwareFact]
    public void TheLastOfTwoActionsForOneTriggerWins()
    {
        LoadActions(4, [.. Action(0x41), .. Action(0x31)]);
        const uint Key = 0x20000a68 + (4 * 300);
        Assert.Equal(0x31u, _keyboard.Long(Key + 40));
        Assert.All(Enumerable.Range(1, 9), i => Assert.Equal(0, _keyboard.Word(Key + 100 + (2 * (uint)i))));
    }

    [FirmwareFact]
    public void SettingsHaveLimits()
    {
        Start(mode: 1);
        foreach ((ushort[] ids, uint min, uint max) in ((ushort[], uint, uint)[])
            [([1], 0, 7), ([2, 234], 0, 1000), ([69, 225, 227, 235, 236, 238, 239, 250, 251, 256], 0, 1), ([98, 99, 155, 156, 252, 257, 278], 0, 2), ([229], 1, 7)])
        {
            foreach (ushort id in ids)
            {
                Assert.Equal((id, 0), (id, SetProperty(id, min)));
                Assert.Equal((id, 0), (id, SetProperty(id, max)));
                Assert.Equal((id, id is 2 or 234 ? 15 : 1), (id, SetProperty(id, max + 1)));
                if (min > 0)
                {
                    Assert.Equal((id, 1), (id, SetProperty(id, min - 1)));
                }
            }
        }

        Assert.All((ushort[])[17, 18, 19, 20, 61, 62, 64, 65], id => Assert.Equal(4, SetProperty(id, 0)));
    }

    /// <summary>With a press distance of its own, each key gets the values of file 72: the press distance, and where Rapid Trigger starts.</summary>
    [FirmwareFact]
    public void GameModeUsesBothDistancesOfItsFile()
    {
        Start(mode: 2);
        SetProperty(250, 1);
        Write(72, [0x63, 0, 1, 30, 1, 29, 0, 30, 0, 29, 1, 12, 3, 3]);
        SetMode(1);
        _keyboard.Press(122);
        _keyboard.Press(10);
        Assert.Equal((30, 12), _keyboard.Distances(4));
        _keyboard.Release(10);
        _keyboard.Press(10);
        Assert.NotEqual((30, 12), _keyboard.Distances(4));
    }

    [FirmwareFact]
    public void GoingBackToMode1LoadsTheChosenProfile()
    {
        Start(mode: 1);
        Assert.Equal(0, SetProperty(110, 2));
        Assert.Equal(_profile, _keyboard.LoadedProfile);
        SetMode(2);
        SetMode(1);
        Assert.Equal(U16(_factory[List], 8), _keyboard.LoadedProfile);
        Assert.Equal(0, SetProperty(110, 9)); // there is no such profile, so the first one is used
        SetMode(2);
        SetMode(1);
        Assert.Equal(_profile, _keyboard.LoadedProfile);
    }

    private static byte[] U16(int value) => BitConverter.GetBytes((ushort)value);

    private static ushort U16(byte[] bytes, int at) => BitConverter.ToUInt16(bytes, at);

    private static byte[] Colour(int i) => [0xff, (byte)(40 * i), (byte)(90 * i), 200];

    private static byte[] Layer(int type, int flags, byte[][] colours, byte[]? keys = null, int speed = 4, int direction = 0) =>
        [(byte)(type >> 8), (byte)type, (byte)flags, (byte)speed, (byte)direction, 0, (byte)colours.Length, .. colours.SelectMany(colour => colour), (byte)(keys ?? AllKeys).Length, .. keys ?? AllKeys];

    private static byte[][] Still(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Layer(0x7e20, 1, [Colour(i + 1)], [.. AllKeys.Where((_, at) => at % count == i)], speed: 0))];

    private static byte[] Ripple() => Layer(0xa209, 1, [Colour(1), Colour(2)]);

    private static byte[] Action(byte options) => [0, 0, 0x34, 0x12, options, 0, 0, 0, 0, 0];

    private void Renew()
    {
        _keyboard.Dispose();
        _keyboard = new FirmwareEmulator();
        _session = 0;
    }

    private byte[] Named(string name, byte[] end)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        return [.. _contents[..30], .. U16(bytes.Length), .. bytes, 0, .. _contents[(33 + U16(_contents, 30))..], .. end];
    }

    private void LoadActions(byte key, byte[] actions)
    {
        Renew();
        Start(mode: 2);
        Write(30300, [0x75, 0, 0, 0, key, (byte)(actions.Length / 10), .. actions]);
        Write(_profile, [.. _contents[..6], .. U16(30300), .. _contents[8..]]);
        SetMode(1);
    }

    /// <summary>Saves each set of layers to a new keyboard in turn, and says how many ran after each.</summary>
    private int[] LayersAfterSaving(params byte[][][] sets)
    {
        Renew();
        Start(mode: 1);
        var running = new List<int>();
        foreach (byte[][] layers in sets)
        {
            SetMode(2);
            int first = 30100 + (100 * (running.Count % 2));
            for (int i = 0; i < layers.Length; i++)
            {
                Write((ushort)(first + i), layers[i]);
            }

            Write(Lighting, [0x69, 0x6c, .. U16(layers.Length), .. Enumerable.Range(first, layers.Length).SelectMany(id => (byte[])[8, 0, .. U16(id)])]);
            SetMode(1);
            running.Add(_keyboard.Layers);
            _keyboard.Draw(frames: 60);
        }

        return [.. running];
    }

    private bool Crashes(params byte[][][] sets)
    {
        try
        {
            LayersAfterSaving(sets);
            return false;
        }
        catch (FirmwareCrashedException)
        {
            return true;
        }
    }

    private byte[] Exchange(byte command, byte[] data) => _keyboard.Send([0, 1, _session, command, .. data, .. new byte[60 - data.Length]]);

    private (int Error, int Status) Send(byte command, params byte[] data)
    {
        byte[] answer = Exchange(command, data);
        return (answer[1], answer[4]);
    }

    private byte[] Do(byte command, params byte[] data)
    {
        byte[] answer = Exchange(command, data);
        Assert.Equal((command, 0, 0), (command, answer[1], answer[4]));
        return answer;
    }

    private void Start(int mode = 0)
    {
        _session = 0;
        _session = Do(Session, 1, 1, 2, 3, 4, 0)[9];
        if (mode != 0)
        {
            SetMode(mode);
        }
    }

    private (int Error, int Status) Stop()
    {
        (int, int) answer = Send(Session, 2, 0, 0, 0, 0, _session);
        _session = 0;
        return answer;
    }

    private void SetMode(int mode) => Do(Set, 3, 0, (byte)mode, 0, 0, 0);

    private int SetProperty(ushort id, uint value) => Send(Set, [.. U16(id), .. BitConverter.GetBytes(value)]).Status;

    private void Write(int id, byte[] contents)
    {
        if (Send(Open, [0, .. U16(id)]).Status != 0)
        {
            Do(Create, U16(id));
            Do(Open, [0, .. U16(id)]);
        }

        Do(BeginWrite, [0, .. BitConverter.GetBytes(contents.Length), .. contents.Take(55)]);
        foreach (byte[] part in contents.Skip(55).Chunk(59))
        {
            Do(WriteMore, [0, .. part]);
        }

        Do(Close, 1, 0);
    }

    private byte[] Read(int id)
    {
        Do(Open, [0, .. U16(id)]);
        int length = BitConverter.ToInt32(Do(Describe, 0), 7);
        var contents = new List<byte>();
        while (contents.Count < length)
        {
            contents.AddRange(Do(ReadMore, 0)[5..]);
        }

        Do(Close, 1, 0);
        return [.. contents.Take(length)];
    }
}
