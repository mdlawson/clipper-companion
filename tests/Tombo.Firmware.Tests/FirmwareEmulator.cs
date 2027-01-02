using System.Buffers.Binary;
using UnicornEngine.Const;
using UnicornEngine;

namespace Tombo.Firmware.Tests;

/// <summary>The firmware stopped, as it would on a real keyboard until that is unplugged.</summary>
public sealed class FirmwareCrashedException(string message) : Exception(message);

/// <summary>
/// The keyboard's own firmware 2.0.70 in an emulator. Real: everything it does with a command, its files on 1 MiB of storage, loading
/// profiles, key actions and lighting, and drawing. Not there: USB, key scanning and timing. Waits for hardware are skipped, and its
/// clocks only move when a method here moves them. The addresses are only right for this version.
/// How far a key is pressed is set here as well, in place of its sensor.
/// </summary>
internal sealed class FirmwareEmulator : IDisposable
{
    private const uint Program = 0x08006000, Return = 0x08100000, StackTop = 0x20018c00;
    private const uint Request = 0x2001fe00, Answer = 0x20011710, State = 0x2000b604, ProfileSetting = 0x2000b843;
    private const uint LayerSlots = 0x2001193c, Lights = 0x20011954, FrameClock = 0x2000d298, SharedBuffer = 0x200111c8, FileTable = 0x200107b0, KeyStates = 0x2000e068;
    private const int StorageSize = 0x100000, BlockSize = 0x1000, KeyStateSize = 48, KeyCount = 78;
    private const ushort AtRest = 1000, Span = 5000;

    /// <summary>For one call, because the firmware can loop forever. A limit in time would make every call 15 ms slower.</summary>
    private const long MaxInstructions = 60_000_000, MaxFrameInstructions = 3_000_000;

    private static readonly Lazy<byte[]> Factory = new(() =>
    {
        using var first = new FirmwareEmulator([.. Enumerable.Repeat((byte)0xff, StorageSize)]);
        first.PlugInHolding(); // a new keyboard stores its settings at its first start
        return first._storage;
    });

    private readonly byte[] _storage;
    private readonly List<string> _warnings = [];
    private readonly List<(string What, int Usage)> _typed = [];
    private Unicorn _cpu;
    private Exception? _failure;
    private string? _crash;
    private byte[]? _sent;
    private bool _isTyping, _isMeasuring, _isScanHooked, _hasRestarted;
    private int _waited;

    /// <summary>A keyboard with factory settings.</summary>
    public FirmwareEmulator()
        : this([.. Factory.Value])
    {
    }

    private FirmwareEmulator(byte[] storage)
    {
        _storage = storage;
        _cpu = Start(profile: 1);
    }

    public int Mode => Byte(State);

    public bool IsFileOpen => Byte(0x20011856) != 0;

    /// <summary>The file of the profile it runs.</summary>
    public ushort LoadedProfile => Word(0x200107a6);

    /// <summary>How many lighting layers are running.</summary>
    public int Layers => Slots().Count(slot => slot != 0);

    /// <summary>What a key shows, as red, green and blue. A still colour is a little different from the stored one.</summary>
    public int Light(int key)
    {
        byte[] colour = Read(Lights + (3 * (uint)key), 3);
        return (colour[0] << 16) | (colour[1] << 8) | colour[2];
    }

    /// <summary>Signs of damage, such as a file written over the next one. Reading them clears them.</summary>
    public IReadOnlyList<string> TakeWarnings()
    {
        string[] warnings = [.. _warnings];
        _warnings.Clear();
        return warnings;
    }

    /// <summary>Gives it a report of 64 bytes and returns its answer.</summary>
    public byte[] Send(ReadOnlySpan<byte> report)
    {
        _cpu.MemWrite(Request, report.ToArray());
        Set(State + 0x14, 120);
        Call(0x080142c4, Request, 0);
        byte[] answer = Read(Answer, 64);
        FinishWriting();
        return answer;
    }

    /// <summary>Lets time pass without a command, in ticks of the timer that ends a session.</summary>
    public void Wait(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            Set(State + 0x15, 1);
            Set(State + 0x14, (byte)Math.Max(0, Byte(State + 0x14) - 1));
            Set(0x20013cd5, Byte(0x200133be));
            Call(0x0801be14);
        }
    }

    /// <summary>Draws this many frames of the lighting, the last layer first, as the keyboard's own loop does.</summary>
    public void Draw(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            byte[] clock = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(clock, Long(FrameClock) + 40);
            _cpu.MemWrite(FrameClock, clock);
            foreach (uint slot in Slots().Where(slot => slot != 0))
            {
                Run(0x0802de90, StackTop, Return, MaxFrameInstructions, slot, 40);
            }
        }
    }

    /// <summary>Presses a key, by its code on the keyboard, and returns what the computer gets.</summary>
    public IReadOnlyList<(string What, int Usage)> Press(int key) => Move(key, isUp: 0, 0x080174a0, 0x08016ca8);

    public IReadOnlyList<(string What, int Usage)> Release(int key) => Move(key, isUp: 1, 0x08018984, 0x08018264);

    /// <summary>Lets macros play for this many milliseconds, and returns what the computer gets.</summary>
    public IReadOnlyList<(string What, int Usage)> Play(int milliseconds)
    {
        _typed.Clear();
        for (int i = 0; i < milliseconds; i++)
        {
            Call(0x080140e0); // the waits of all macros
            Set(0x2000f16d, 0); // USB has taken the last report
            Set(0x2000d863, 0);
            Call(0x0800bca0);
            Set(0x2000d863, 0);
            Call(0x08015418);
        }

        return [.. _typed];
    }

    /// <summary>Whether a key, but not Ctrl, Alt, Shift or Win, is down in the report for the computer.</summary>
    public bool IsDown(int usage) => (Byte(0x2000ef9a + ((uint)usage / 8)) & (1 << (usage % 8))) != 0;

    /// <summary>The press distance that a key uses now, and the depth where Rapid Trigger starts, in tenths of a millimetre.</summary>
    public (int Press, int RapidStart) Distances(int key)
    {
        byte[] state = Read(KeyStates + (KeyStateSize * (Call(0x08011cd8, (uint)key) & 0xff)), KeyStateSize);
        return (state[26], state[31]);
    }

    /// <summary>Gives every key a calibration, as if it had been pressed down once. The keyboard must load its profile after this.</summary>
    public void Calibrate()
    {
        foreach (byte key in Tombo.Formats.KeyboardModel.Clipper.Iso.Keys)
        {
            uint state = StateOf(key);
            Set(state, 1);
            SetWord(state + 2, AtRest);
            SetWord(state + 4, AtRest + Span);
            Set(state + 8, Span / 100);
            Set(state + 9, (byte)KindOf(key));
        }
    }

    /// <summary>There are three tables of distances, and the firmware knows which one fits the switch of each key.</summary>
    public int KindOf(int key) => (int)(Call(0x08029f3c, (StateOf(key) - KeyStates) / KeyStateSize) & 0xff);

    /// <summary>Sets what a key's sensor says, from 0 at rest to 1 at the bottom.</summary>
    public void SetDepth(int key, double signal) => SetWord(StateOf(key) + 10, (ushort)(AtRest + Math.Round(signal * Span)));

    /// <summary>The signal at this many tenths of a millimetre, as the press distance of a key there has it.</summary>
    public double SignalAt(int key, byte tenths)
    {
        uint state = StateOf(key);
        byte[] before = Read(state, KeyStateSize);
        Call(0x0800c7a0, (state - KeyStates) / KeyStateSize, tenths);
        double signal = (Word(state + 18) - AtRest) / (double)Span;
        _cpu.MemWrite(state, before);
        return signal;
    }

    /// <summary>Turns Rapid Trigger on for a key until the next profile is loaded. Distances in tenths of a millimetre.</summary>
    public void SetRapidTrigger(int key, bool isContinuous, int start, int press, int release)
    {
        uint state = StateOf(key);
        byte[] values = [isContinuous ? (byte)3 : (byte)1, (byte)start, (byte)press, (byte)release, 0, 0];
        _cpu.MemWrite(state + 30, values);
        Set(state, 1);
    }

    /// <summary>Lets the firmware decide whether a key at its depth counts as pressed. Nothing is sent.</summary>
    public bool Scan(int key)
    {
        if (!_isScanHooked)
        {
            _isScanHooked = true;
            foreach (uint address in (uint[])[0x080174a0, 0x08018984])
            {
                Hook(address, () =>
                {
                    if (_isMeasuring)
                    {
                        _cpu.RegWrite(Arm.UC_ARM_REG_PC, Register(Arm.UC_ARM_REG_LR));
                    }
                });
            }
        }

        uint state = StateOf(key);
        byte position = (byte)((state - KeyStates) / KeyStateSize);
        SetWord(0x20012e43, (ushort)(position | (position << 8)));
        Set(0x200137c8, 1);
        Set(0x200137c9, 0);
        _isMeasuring = true;
        Call(0x0801fb50);
        _isMeasuring = false;
        return Byte(state) != 1;
    }

    /// <summary>What it would send as a controller: buttons, the two triggers, and the left and right stick with right and up as positive.</summary>
    public (ushort Buttons, byte LeftTrigger, byte RightTrigger, short LeftX, short LeftY, short RightX, short RightY) Controller()
    {
        const uint Report = 0x2000f159;
        Call(0x0801674c);
        return (Word(Report + 2), Byte(Report + 4), Byte(Report + 5), (short)Word(Report + 6), (short)Word(Report + 8), (short)Word(Report + 10), (short)Word(Report + 12));
    }

    /// <summary>The kinds of USB interface it would offer after a restart.</summary>
    public IReadOnlyList<(byte Class, byte Subclass, byte Protocol)> UsbInterfaces()
    {
        Call(0x08026a30);
        byte[] text = Read(0x200000b4, 512);
        var found = new List<(byte, byte, byte)>();
        for (int at = 0; at < BitConverter.ToUInt16(text, 2) && text[at] > 0; at += text[at])
        {
            if (text[at + 1] == 4)
            {
                found.Add((text[at + 5], text[at + 6], text[at + 7]));
            }
        }

        return found;
    }

    /// <summary>The keys that are down, as the computer gets them.</summary>
    public byte[] KeyReport() => Read(0x2000ef98, 32);

    /// <summary>How often the computer asks each USB endpoint, as the keyboard would say after a restart.</summary>
    public IReadOnlyList<byte> UsbIntervals()
    {
        Call(0x08026a30);
        byte[] text = Read(0x200000b4, 512);
        var found = new List<byte>();
        for (int at = 0; at < BitConverter.ToUInt16(text, 2) && text[at] > 0; at += text[at])
        {
            if (text[at + 1] == 5)
            {
                found.Add(text[at + 6]);
            }
        }

        return found;
    }

    /// <summary>The USB product number it would have after a restart.</summary>
    public int UsbProduct()
    {
        Call(0x08026a30);
        return Word(0x2000019a);
    }

    /// <summary>Lets it go on telling about its keys, as if the PC had taken everything that it sent. Null when it doesn't tell anything.</summary>
    public byte[]? NextReading()
    {
        _sent = null;
        for (int i = 0; i < 9 && _sent is null && Byte(0x20012afb) != 0; i++)
        {
            Set(0x2000f16d, 0);
            Set(0x2000f178, 0);
            Set(0x2000030d, 1);
            Call(0x0801a758);
        }

        Set(0x2000f16d, 0);
        Set(0x2000f178, 0);
        return _sent;
    }

    private uint Keep(byte[] message)
    {
        _sent = message;
        return 0;
    }

    /// <summary>Cuts the power and starts it again with the same storage.</summary>

    public void Replug()
    {
        byte profile = _crash is null ? Byte(ProfileSetting) : (byte)1;
        _cpu.Close();
        (_crash, _isTyping, _isScanHooked) = (null, false, false);
        _cpu = Start(profile == 0 ? (byte)1 : profile);
    }

    /// <summary>
    /// Cuts the power and starts it again with keys held down. Other than after <see cref="Replug"/>, the firmware itself looks for held keys
    /// and reads its stored settings. This comes before it starts USB. Returns how long it waited for the keys and for the storage, in milliseconds.
    /// </summary>
    public int PlugInHolding(params int[] keys)
    {
        _cpu.Close();
        (_crash, _isTyping, _isScanHooked, _waited) = (null, false, false, 0);
        _cpu = Start(profile: null, keys);
        return _waited;
    }

    /// <summary>Lets it store its settings and restart, as it does by itself a moment after a setting that needs a restart. False if it has no reason to.</summary>
    public bool RestartsByItself()
    {
        _hasRestarted = false;
        Set(0x2000f2d8, 0); // its timer has run out
        Call(0x08032b50);
        return _hasRestarted;
    }

    /// <summary>Lets it store settings that are not stored yet, as it does by itself after a moment.</summary>
    public void StoreSettings()
    {
        SetWord(0x2000d868, 0); // its timer has run out
        Call(0x0801e850);
    }

    /// <summary>Cuts the power after this many more writes or erased blocks. Every method then fails until it is plugged in again.</summary>
    public int? StepsUntilPowerCut { get; set; }

    /// <summary>Stores a calibration, in place of the one from the factory.</summary>
    public void StoreCalibration()
    {
        Calibrate();
        Call(0x0801dfe8);
    }

    /// <summary>Everything in the storage, files, settings and calibration.</summary>
    public byte[] Stored() => [.. _storage];

    public byte[] StoredCalibration() => _storage[0xff000..0xff400];

    /// <summary>All files in its storage.</summary>
    public Dictionary<ushort, byte[]> Files()
    {
        byte[] table = Read(FileTable, 0x800);
        var files = new Dictionary<ushort, byte[]>();
        for (int at = 48; at < table.Length; at += 8)
        {
            ushort id = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(at));
            if (id is not (0 or 0xffff))
            {
                int start = BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(at + 2));
                files[id] = _storage[start..(start + BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(at + 6)))];
            }
        }

        return files;
    }

    public byte[] Read(uint address, int length)
    {
        byte[] bytes = new byte[length];
        _cpu.MemRead(address, bytes);
        return bytes;
    }

    public ushort Word(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));

    public uint Long(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));

    public void Dispose() => _cpu.Close();

    /// <param name="profile">The profile in use, or null to let the firmware read its stored settings.</param>
    /// <param name="held">Keys that are held down meanwhile. Only looked at without a profile.</param>
    private Unicorn Start(byte? profile, int[]? held = null)
    {
        var cpu = new Unicorn(Common.UC_ARCH_ARM, Common.UC_MODE_THUMB | Common.UC_MODE_MCLASS);
        _cpu = cpu;
        foreach ((uint address, uint size) in ((uint, uint)[])[(0x08000000, 0x200000), (0x20000000, 0x20000), (0x40000000, 0x10000000), (0xa0000000, 0x10000), (0xe0000000, 0x100000)])
        {
            cpu.MemMap(address, size, Common.UC_PROT_ALL);
        }

        cpu.MemWrite(Program, FirmwareFile.Clipper.Contents);
        cpu.MemWrite(Return, [0xfe, 0xe7, 0xfe, 0xe7]); // an endless loop, where every call comes back to
        cpu.MemWrite(0xe000ed88, [0, 0, 0xf0, 0]); // turns on the floating point unit
        cpu.RegWrite(Arm.UC_ARM_REG_FPEXC, 0x40000000);
        Run(0x080061e8, 0x20018cd8, 0x0802b51c, MaxInstructions);

        // The C library's memory routines are done here, because the emulator trips over their conditional returns.
        Replace(Copy, 0x08006590, 0x080067ec, 0x0800661a, 0x08006850);
        Replace((address, length, value) => Fill(address, length, (byte)value), 0x0800669e);
        Replace((address, length, _) => Fill(address, length, 0), 0x080066ae, 0x080066f2);
        Replace((milliseconds, _, _) => Wait(milliseconds), 0x0801bee8);
        Replace((_, _, _) => 0, 0x0801bf0c, 0x08020f00); // shorter waits for hardware
        Replace((_, _, _) => Restarted(), 0x08020f90);
        Replace((sensors, _, _) => Measure(sensors, held ?? []), 0x08030a2c);
        Replace(ReadStorage, 0x080223e0);
        Replace(WriteStorage, 0x080222e0);
        Replace(EraseStorage, 0x08022270);
        Replace((_, _, message) => Keep(Read(message, 64)), 0x08035bac); // sends over USB

        Call(0x08012ee0);
        Set(State, 1);
        Set(State + 0x10, 2); // the ISO layout
        Set(0x20013cbd, 78);
        if (profile is { } number)
        {
            Set(ProfileSetting, number);
        }
        else
        {
            Call(0x080155c4);
        }

        Call(0x080168fc);
        if ((Call(0x0802a778, 0x0802a3d1, 0x0802a76d, 0x0802a159, 0x0802a149) & 1) == 0)
        {
            throw new FirmwareCrashedException("The lighting didn't start.");
        }

        Call(0x08007020);
        FinishWriting();
        Call(0x0802b0c8, 0);
        return cpu;
    }

    private IEnumerable<uint> Slots() => Enumerable.Range(0, 6).Select(i => Long(LayerSlots + (4 * (uint)i))).ToArray();

    private void FinishWriting()
    {
        Set(0x20013cc2, 0);
        Set(0x20013cc3, 0);
        Call(0x0802e6a0);
    }

    private List<(string What, int Usage)> Move(int key, byte isUp, uint first, uint then)
    {
        if (!_isTyping)
        {
            _isTyping = true;
            foreach ((uint address, string what) in ((uint, string)[])[(0x080193d8, "down"), (0x08019488, "up"), (0x08019570, "media down"), (0x080195a4, "media up")])
            {
                Hook(address, () => _typed.Add((what, (ushort)Register(Arm.UC_ARM_REG_R0))));
            }

            for (uint i = 0; i < KeyCount; i++)
            {
                Set(KeyStates + (KeyStateSize * i), 1);
            }
        }

        uint position = Call(0x08011cd8, (uint)key) & 0xff;
        Set(KeyStates + (KeyStateSize * position), isUp);
        _typed.Clear();
        Call(first, (uint)key);
        Call(then, (uint)key);
        for (int i = 0; i < 12; i++)
        {
            Set(0x2000d863, 0);
            Call(0x08015418);
        }

        return [.. _typed];
    }

    private uint Call(uint function, params uint[] arguments) => Run(function, StackTop, Return, MaxInstructions, arguments);

    private uint Run(uint start, uint stack, uint stop, long maxInstructions, params uint[] arguments)
    {
        if (_crash is not null)
        {
            throw new FirmwareCrashedException(_crash);
        }

        int[] registers = [Arm.UC_ARM_REG_R0, Arm.UC_ARM_REG_R1, Arm.UC_ARM_REG_R2, Arm.UC_ARM_REG_R3];
        for (int i = 0; i < arguments.Length; i++)
        {
            _cpu.RegWrite(registers[i], arguments[i]);
        }

        _cpu.RegWrite(Arm.UC_ARM_REG_SP, stack);
        _cpu.RegWrite(Arm.UC_ARM_REG_LR, Return | 1);
        try
        {
            _cpu.EmuStart(start | 1, stop, 0, maxInstructions);
        }
        catch (UnicornEngineException e)
        {
            _crash = $"The firmware crashed at {Register(Arm.UC_ARM_REG_PC):x8}: {e.Message}";
        }

        if (_failure is not null)
        {
            throw new InvalidOperationException("The emulator failed.", _failure);
        }

        if (_crash is null && Register(Arm.UC_ARM_REG_PC) != stop)
        {
            _crash = $"The firmware is stuck near {Register(Arm.UC_ARM_REG_PC):x8}.";
        }

        return _crash is null ? Register(Arm.UC_ARM_REG_R0) : throw new FirmwareCrashedException(_crash);
    }

    private uint Register(int register) => (uint)_cpu.RegRead(register);

    private uint StateOf(int key) => KeyStates + (KeyStateSize * (Call(0x08011cd8, (uint)key) & 0xff));

    private void SetWord(uint address, ushort value) => _cpu.MemWrite(address, BitConverter.GetBytes(value));

    private byte Byte(uint address) => Read(address, 1)[0];

    private void Set(uint address, byte value) => _cpu.MemWrite(address, [value]);

    /// <summary>Runs this instead of the firmware's functions. It gets their first three arguments and gives back their result.</summary>
    private void Replace(Func<uint, uint, uint, uint> function, params uint[] addresses)
    {
        foreach (uint address in addresses)
        {
            Hook(address, () =>
            {
                uint result = function(Register(Arm.UC_ARM_REG_R0), Register(Arm.UC_ARM_REG_R1), Register(Arm.UC_ARM_REG_R2));
                _cpu.RegWrite(Arm.UC_ARM_REG_R0, result);
                _cpu.RegWrite(Arm.UC_ARM_REG_PC, Register(Arm.UC_ARM_REG_LR));
            });
        }
    }

    private void Hook(uint address, Action action) => _cpu.AddCodeHook(
        (cpu, _, _, _) =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                _failure = e; // an exception must not leave through the emulator's own code
                cpu.EmuStop();
            }
        },
        address,
        address);

    private uint Copy(uint to, uint from, uint length)
    {
        if (length > 0)
        {
            _cpu.MemWrite(to, Read(from, (int)length));
        }

        return to;
    }

    private uint Fill(uint address, uint length, byte value)
    {
        if (length > 0)
        {
            byte[] bytes = new byte[length];
            Array.Fill(bytes, value);
            _cpu.MemWrite(address, bytes);
        }

        return address;
    }

    private uint Wait(uint milliseconds)
    {
        _waited += (int)milliseconds;
        return 0;
    }

    private uint Restarted()
    {
        _hasRestarted = true;
        return 0;
    }

    /// <summary>Gives the firmware what its sensors say while it starts: 14 bits, and two that check them.</summary>
    private uint Measure(uint group, int[] held)
    {
        uint layout = Byte(State + 0x10);
        uint first = Byte(0x08039df6 + (5 * layout) + group), count = Byte(0x08039de2 + (4 * layout) + group);
        for (uint i = 0; i < count; i++)
        {
            bool isHeld = held.Contains(Byte(0x080389c0 - 78 + (78 * layout) + first + i));
            ushort value = isHeld ? (ushort)11500 : (ushort)9500;
            int check = Byte(0x08038b9b + (uint)(value >> 8)) ^ Byte(0x08038b9b + (uint)(value & 0xff));
            SetWord(0x2000f2e0 + (46 * group) + (2 * i), (ushort)(value | (check << 8)));
        }

        return 0;
    }

    private uint ReadStorage(uint from, uint to, uint length)
    {
        if (to is >= SharedBuffer and <= SharedBuffer + 1024 && to + length > SharedBuffer + 1024)
        {
            _warnings.Add($"{length} bytes were read into a buffer of 1024, over other settings.");
        }

        byte[] bytes = new byte[length];
        Array.Fill(bytes, (byte)0xff);
        if (from < _storage.Length) // the firmware also opens some numbers that are no files, with any address
        {
            _storage.AsSpan((int)from, (int)Math.Min(length, _storage.Length - from)).CopyTo(bytes);
        }

        _cpu.MemWrite(to, bytes);
        return 0;
    }

    private uint WriteStorage(uint to, uint from, uint length)
    {
        if (to + length > _storage.Length)
        {
            _warnings.Add($"A write of {length} bytes at {to:x} is outside the storage.");
            return 0;
        }

        if (!HasPower())
        {
            return 0;
        }

        byte[] bytes = Read(from, (int)length);
        if (to / BlockSize != (to + length - 1) / BlockSize)
        {
            _warnings.Add($"A write of {length} bytes at {to:x} goes into the next file.");
        }
        else if (bytes.Where((value, i) => (_storage[to + i] & value) != value).Any())
        {
            _warnings.Add($"A write at {to:x} goes over used storage.");
        }

        for (int i = 0; i < bytes.Length; i++)
        {
            _storage[to + i] &= bytes[i]; // like flash memory, which can only clear bits
        }

        return 0;
    }

    /// <summary>Whether the power is still there for one more change of the storage.</summary>
    private bool HasPower()
    {
        if (StepsUntilPowerCut is not { } steps)
        {
            return true;
        }

        if (steps > 0)
        {
            StepsUntilPowerCut = steps - 1;
            return true;
        }

        _crash = "The power was cut.";
        _cpu.EmuStop();
        return false;
    }

    private uint EraseStorage(uint address, uint second, uint third)
    {
        if (!HasPower())
        {
            return 0;
        }

        if (address >= _storage.Length)
        {
            _warnings.Add($"Erasing at {address:x} is outside the storage.");
            return 0;
        }

        _storage.AsSpan((int)(address / BlockSize * BlockSize), BlockSize).Fill(0xff);
        return 0;
    }
}
