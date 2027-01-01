using System.Buffers.Binary;
using UnicornEngine;
using UnicornEngine.Const;

namespace Clipper.Firmware.Tests;

/// <summary>
/// The firmware 2.8.171 of a Vanguard Pro 96 in an emulator. Real: everything it does with a command, its files, loading profiles, key actions, macros
/// and drawing the lighting. Not there: USB, key scanning, the real storage chip, the screen and timing. Nobody has compared it with a real keyboard.
/// The addresses are only right for this version.
/// </summary>
internal sealed class VanguardEmulator : IDisposable
{
    private const uint Program = 0x08020000, Return = 0x081ff000, StackTop = 0x200d7000;
    private const uint StartCode = 0x08020258, Main = 0x08071d58, MainLoop = 0x08071f7a, MainEnd = 0x080720b4, DriversEnd = 0x08032000, FirstDriver = 0x08021000, WaitForScreen = 0x080244c4;
    private const uint Request = 0x200e0000, Answer = 0x2008001c, HandleRequest = 0x08066fa0;
    private const uint WriteTable = 0x080775b0, WriteTableDelay = 0x20087dd2;
    private const uint LayerSlots = 0x20084454, Lights = 0x200844bc, DrawLayer = 0x08076584;
    private const uint KeyStates = 0x20051ea0, PositionOf = 0x0805a5a4;
    private const int KeyStateSize = 64, KeyCount = 139, SlotCount = 10, BlockSize = 0x1000;

    /// <summary>The firmware can loop forever. Counting instructions makes each of them slow, and a limit in time makes each call 15 ms slower.</summary>
    private const long MaxInstructions = 80_000_000, MaxStartMicroseconds = 60_000_000;

    private static readonly int[] Arguments = [Arm.UC_ARM_REG_R0, Arm.UC_ARM_REG_R1, Arm.UC_ARM_REG_R2, Arm.UC_ARM_REG_R3];

    private static readonly Lazy<Storage> Factory = new(() =>
    {
        using var first = new VanguardEmulator(new Storage([], []));
        first.FinishWriting();
        return first._storage;
    });

    private readonly List<string> _warnings = [];
    private readonly List<(string What, int Usage)> _typed = [];
    private Storage _storage;
    private Unicorn _cpu = null!;
    private Exception? _failure;
    private string? _crash;
    private bool _isTyping;
    private int _steps, _cutAt = int.MaxValue;

    /// <summary>A keyboard with factory settings.</summary>
    public VanguardEmulator()
        : this(Factory.Value.Copy())
    {
    }

    private VanguardEmulator(Storage storage)
    {
        _storage = storage;
        Start();
    }

    /// <summary>How many times it changed its storage since it was made.</summary>
    public int StorageSteps => _steps;

    /// <summary>How many lighting layers are running.</summary>
    public int Layers => Slots().Length;

    /// <summary>What a key shows, as red, green and blue.</summary>
    public int Light(int key)
    {
        byte[] colour = Read(Lights + (3 * (uint)key), 3);
        return (colour[0] << 16) | (colour[1] << 8) | colour[2];
    }

    /// <summary>Signs of damage. Reading them clears them.</summary>
    public IReadOnlyList<string> TakeWarnings()
    {
        string[] warnings = [.. _warnings];
        _warnings.Clear();
        return warnings;
    }

    /// <summary>Gives it a message of 1024 bytes and returns its answer.</summary>
    public byte[] Send(ReadOnlySpan<byte> message)
    {
        _cpu.MemWrite(Request, message.ToArray());
        Call(HandleRequest, Request);
        byte[] answer = Read(Answer, 1024);
        Call(WriteTable);
        return answer;
    }

    /// <summary>Draws this many frames of the lighting, the last layer first.</summary>
    public void Draw(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            foreach (uint slot in Slots().Reverse())
            {
                Call(DrawLayer, slot, 40);
            }
        }
    }

    /// <summary>Presses a key, by its code on the keyboard, and returns what the computer gets within this many milliseconds.</summary>
    public IReadOnlyList<(string What, int Usage)> Press(int key, int milliseconds = 20) => Move(key, 0, milliseconds, 0x0805fe30, 0x08061f88, 0x0805f600);

    public IReadOnlyList<(string What, int Usage)> Release(int key, int milliseconds = 20) => Move(key, 1, milliseconds, 0x08061998, 0x08060c5c, 0x08060848);

    /// <summary>Lets time pass for macros and holding, and returns what the computer gets.</summary>
    public IReadOnlyList<(string What, int Usage)> Play(int milliseconds)
    {
        _typed.Clear();
        PassTime(milliseconds);
        return [.. _typed];
    }

    /// <summary>Lets this many more changes of the storage through. Then the power is gone, halfway through the last one.</summary>
    public void CutPowerAfter(int steps) => _cutAt = _steps + steps;

    /// <summary>Cuts the power, unless that happened before, and starts it again with the same storage.</summary>
    public void Replug()
    {
        if (_crash is null && _steps < _cutAt)
        {
            FinishWriting();
        }

        _cpu.Close();
        (_crash, _isTyping, _cutAt) = (null, false, int.MaxValue);
        _storage = _storage.Copy();
        Start();
    }

    public byte[] Read(uint address, int length)
    {
        byte[] bytes = new byte[length];
        _cpu.MemRead(address, bytes);
        return bytes;
    }

    public void Dispose() => _cpu.Close();

    private uint Long(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));

    private uint[] Slots() => [.. Enumerable.Range(0, SlotCount).Select(i => Long(LayerSlots + (4 * (uint)i))).Where(slot => slot != 0)];

    private void Start()
    {
        _cpu = new Unicorn(Common.UC_ARCH_ARM, Common.UC_MODE_THUMB | Common.UC_MODE_MCLASS);
        foreach ((uint address, uint size) in ((uint, uint)[])
            [(0x08000000, 0x400000), (0x0bf00000, 0x100000), (0x20000000, 0x100000), (0x40000000, 0x10000000), (0x50000000, 0x10000000), (0x90000000, 0x4000000), (0xe0000000, 0x100000)])
        {
            _cpu.MemMap(address, size, Common.UC_PROT_ALL);
        }

        byte[] program = FirmwareFile.Vanguard.Contents;
        _cpu.MemWrite(Program, program);
        _cpu.MemWrite(Return, [0xfe, 0xe7, 0xfe, 0xe7]); // an endless loop, where every call comes back to
        _cpu.MemWrite(0xe000ed88, [0, 0, 0xf0, 0]); // turns on the floating point unit
        _cpu.RegWrite(Arm.UC_ARM_REG_FPEXC, 0x40000000);
        Run(StartCode, StackTop + 0xdf8, Main);
        ReplaceStorage();
        foreach (uint driver in DriversOfMain(program).Append(WaitForScreen).Distinct())
        {
            Replace(driver, () => { });
        }

        Run(Main, StackTop + 0xdf8, MainLoop);
    }

    /// <summary>The functions for hardware that the main program starts with. There is no hardware to set up.</summary>
    private static IEnumerable<uint> DriversOfMain(byte[] program)
    {
        for (uint at = Main; at < MainEnd; at += 2)
        {
            int first = BitConverter.ToUInt16(program, (int)(at - Program)), second = BitConverter.ToUInt16(program, (int)(at + 2 - Program));
            if ((first & 0xf800) != 0xf000 || (second & 0xd000) != 0xd000)
            {
                continue; // not a call
            }

            int sign = (first >> 10) & 1, high = 1 - (((second >> 13) & 1) ^ sign), low = 1 - (((second >> 11) & 1) ^ sign);
            int offset = (sign << 24) | (high << 23) | (low << 22) | ((first & 0x3ff) << 12) | ((second & 0x7ff) << 1);
            uint target = (uint)(at + 4 + ((offset << 7) >> 7));
            if (target is > FirstDriver and < DriversEnd)
            {
                yield return target;
            }

            at += 2;
        }
    }

    private void ReplaceStorage()
    {
        Replace(0x080228a0, () => ReadStorage(Argument(1), Argument(2), (int)Argument(3)));
        Replace(0x08022a58, () => WriteStorage(Argument(1), Argument(2), (int)Argument(3)));
        Replace(0x08022760, () =>
        {
            if (HasPower(out _))
            {
                _storage.Blocks.Remove(Argument(1) / BlockSize);
            }
        });
        Replace(0x0802268c, () =>
        {
            if (_storage.Blocks.Count > 0)
            {
                _warnings.Add("The whole storage was erased.");
            }

            _storage.Blocks.Clear();
        });
        Replace(0x080249f8, () =>
        {
            (uint buffer, int length, int from) = SmallMemoryArguments();
            _cpu.MemWrite(buffer, [.. Enumerable.Range(from, length).Select(i => _storage.Small.GetValueOrDefault(i, (byte)0xff))]);
        });
        Replace(0x08024d1c, () =>
        {
            (uint buffer, int length, int to) = SmallMemoryArguments();
            byte[] bytes = Read(buffer, length);
            for (int i = 0; i < length && HasPower(out _); i += length)
            {
                for (int k = 0; k < length; k++)
                {
                    _storage.Small[to + k] = bytes[k];
                }
            }
        });
        foreach (uint wait in (uint[])[0x080224b0, 0x0802299c, 0x0802237c, 0x0802288c, 0x08022840])
        {
            Replace(wait, () => { });
        }
    }

    private (uint Buffer, int Length, int Address) SmallMemoryArguments()
    {
        uint stack = Register(Arm.UC_ARM_REG_SP);
        return (Long(stack), (int)(Long(stack + 4) & 0xffff), (int)(((Argument(1) & 0xff) << 8) | (Argument(2) & 0xff)));
    }

    private void ReadStorage(uint to, uint from, int length)
    {
        if (length > 0)
        {
            _cpu.MemWrite(to, [.. Enumerable.Range(0, length).Select(i => _storage.Blocks.TryGetValue((from + (uint)i) / BlockSize, out byte[]? block) ? block[(from + i) % BlockSize] : (byte)0xff)]);
        }
    }

    private void WriteStorage(uint from, uint to, int length)
    {
        if (!HasPower(out bool isLast))
        {
            return;
        }

        byte[] bytes = Read(from, isLast ? length / 2 : length);
        bool isOver = false;
        for (uint i = 0; i < bytes.Length; i++)
        {
            if (!_storage.Blocks.TryGetValue((to + i) / BlockSize, out byte[]? block))
            {
                _storage.Blocks[(to + i) / BlockSize] = block = new byte[BlockSize];
                Array.Fill(block, (byte)0xff);
            }

            ref byte stored = ref block[(to + i) % BlockSize];
            isOver |= (stored & bytes[i]) != bytes[i];
            stored &= bytes[i]; // like flash memory, which can only clear bits
        }

        if (isOver)
        {
            _warnings.Add($"A write at {to:x} goes over used storage.");
        }
    }

    private bool HasPower(out bool isLast)
    {
        isLast = ++_steps == _cutAt;
        return _steps <= _cutAt;
    }

    /// <summary>It writes its table of files a while after the last change.</summary>
    private void FinishWriting()
    {
        _cpu.MemWrite(WriteTableDelay, [0, 0]);
        Call(WriteTable);
    }

    private List<(string What, int Usage)> Move(int key, byte isUp, int milliseconds, params uint[] steps)
    {
        if (!_isTyping)
        {
            _isTyping = true;
            foreach ((uint address, string what) in ((uint, string)[])[(0x08062548, "down"), (0x08062714, "up"), (0x08062504, "media")])
            {
                Hook(address, () => _typed.Add((what, (ushort)Argument(0))));
            }

            for (uint i = 0; i < KeyCount; i++)
            {
                _cpu.MemWrite(KeyStates + (KeyStateSize * i), [1]);
            }
        }

        _typed.Clear();
        _cpu.MemWrite(KeyStates + (KeyStateSize * (Call(PositionOf, (uint)key) & 0xff)), [isUp]);
        foreach (uint step in steps)
        {
            Call(step, (uint)key);
        }

        PassTime(milliseconds);
        return [.. _typed];
    }

    private void PassTime(int milliseconds)
    {
        for (int i = 0; i < milliseconds; i++)
        {
            _cpu.MemWrite(0x200544d4, [0]);
            _cpu.MemWrite(0x2007f698, [0, 0x80, 0x0e, 0x20]);
            foreach (uint timer in (uint[])[0x08062fa4, 0x08076a0c, 0x08076a88, 0x0805bacc])
            {
                Call(timer);
            }

            foreach (uint report in (uint[])[0x08057448, 0x0805bbe8, 0x0805d1bc, 0x0805bfcc])
            {
                _cpu.MemWrite(0x200516fe, [0]); // USB has taken the last report
                Call(report);
            }
        }
    }

    private uint Call(uint function, params uint[] arguments) => Run(function, StackTop, Return, arguments);

    private uint Run(uint start, uint stack, uint stop, params uint[] arguments)
    {
        if (_crash is not null)
        {
            throw new FirmwareCrashedException(_crash);
        }

        for (int i = 0; i < arguments.Length; i++)
        {
            _cpu.RegWrite(Arguments[i], arguments[i]);
        }

        _cpu.RegWrite(Arm.UC_ARM_REG_SP, stack);
        _cpu.RegWrite(Arm.UC_ARM_REG_LR, Return | 1);
        try
        {
            bool isStart = start is StartCode or Main;
            _cpu.EmuStart(start | 1, stop, isStart ? MaxStartMicroseconds : 0, isStart ? 0 : MaxInstructions);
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

        return _crash is null ? Argument(0) : throw new FirmwareCrashedException(_crash);
    }

    private uint Argument(int index) => Register(Arguments[index]);

    private uint Register(int register) => (uint)_cpu.RegRead(register);

    /// <summary>Runs this instead of one of the firmware's functions, which then returns 0.</summary>
    private void Replace(uint address, Action action) => Hook(address, () =>
    {
        action();
        _cpu.RegWrite(Arm.UC_ARM_REG_R0, 0);
        _cpu.RegWrite(Arm.UC_ARM_REG_PC, Register(Arm.UC_ARM_REG_LR));
    });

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

    /// <param name="Blocks">What was written to the large storage, by block.</param>
    /// <param name="Small">The small memory for settings.</param>
    private sealed record Storage(Dictionary<uint, byte[]> Blocks, Dictionary<int, byte> Small)
    {
        public Storage Copy() => new(Blocks.ToDictionary(block => block.Key, block => (byte[])[.. block.Value]), new(Small));
    }
}
