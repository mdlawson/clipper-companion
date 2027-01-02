using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Tombo.Formats;

namespace Tombo.Core.Simulation;

/// <summary>A pretend keyboard with made-up data, for tests and for the app's --simulate option. It never touches USB.</summary>
public sealed class SimulatedKeyboard : KeyboardConnector
{
    private bool _isConnected = true;
    private HashSet<ushort> _neverThere = [];
    private bool _restartsWhenOpened;
    private readonly byte[]?[] _layerSlots = new byte[]?[6];

    private const ushort ModeProperty = 3;

    public override event EventHandler? DevicesChanged;

    public KeyboardModel Model { get; private init; } = KeyboardModel.Clipper;

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            _isConnected = value;
            Restart();
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Adds a reply for another program before each real one.</summary>
    public bool HasOtherProgram { get; init; }

    /// <summary>Applied to every 20th reply, because Windows sleeps for at least about 15 ms.</summary>
    public TimeSpan ReplyDelay { get; init; }

    /// <summary>How far a key is pressed, in millimetres, for its code. Every key moves by itself unless this is set.</summary>
    public Func<byte, double> Depth { get; set; } = MadeUpDepth;

    /// <summary>What it tells about its keys, or null. This goes on when the connection ends, and other answers get lost meanwhile.</summary>
    internal byte? ReadingItem { get; set; }

    /// <summary>How long it takes for each message about its keys.</summary>
    internal TimeSpan BetweenReadings { get; set; } = TimeSpan.FromMilliseconds(8);

    internal Dictionary<ushort, byte[]> Files { get; } = [];

    internal Dictionary<ushort, byte[]> Properties { get; } = [];

    internal List<byte[]> Requests { get; } = [];

    internal byte? ActiveSession { get; set; }

    /// <summary>The number that it gives to a session.</summary>
    internal byte SessionNumber { get; init; } = 0x21;

    /// <summary>How long nothing was sent, in ticks of the keyboard's own timer.</summary>
    internal int IdleTicks { get; set; }

    internal bool IsFileOpen { get; set; }

    /// <summary>A file was open when a session ended. Then no file can be opened until it is unplugged.</summary>
    internal bool IsFileStuck { get; private set; }

    /// <summary>How often a file was created that was already there, which leaves an empty second one.</summary>
    internal int TwinsMade { get; set; }

    /// <summary>How often a file was written that is too long, which damages the next one.</summary>
    internal int WritesOverNextFile { get; set; }

    /// <summary>How often it loaded the profiles while a name was also the number of a file.</summary>
    internal int LoadsOfFilesFromNames { get; private set; }

    /// <summary>Returns true to leave a request unanswered.</summary>
    internal Func<byte[], bool>? DropsReply { get; set; }

    /// <summary>Changes a reply before it is sent.</summary>
    internal Action<byte[], byte[]>? ChangesReply { get; set; }

    /// <summary>Makes a request go wrong. Gets the request's number, counted from 0, and the request.</summary>
    internal Func<int, byte[], SimulatedFault>? Fault { get; set; }

    /// <summary>The files the keyboard is running on. It loads them when it starts, on the return to normal mode, and when the list of profiles is written.</summary>
    internal HashSet<ushort>? Loaded { get; private set; }

    /// <summary>True until it is unplugged: it answers nothing.</summary>
    internal bool IsFrozen { get; set; }

    /// <summary>How often it went back to normal mode while a stored profile missed one of its files.</summary>
    internal int ReturnsWithMissingFiles { get; set; }

    /// <summary>How often it loaded a profile with more layers than it can clear.</summary>
    internal int LoadsOfTooManyLayers { get; private set; }

    /// <summary>How many layers it left out so far, because it can't show them.</summary>
    internal int LayersLeftOut { get; private set; }

    /// <summary>How many times a changed setting still reads back its old value.</summary>
    internal int StaleReads { get; set; }

    public static SimulatedKeyboard WithSampleData(bool hasOtherProgram = false, TimeSpan replyDelay = default)
    {
        var keyboard = new SimulatedKeyboard { HasOtherProgram = hasOtherProgram, ReplyDelay = replyDelay };
        keyboard.Files[72] = [1, 2, 3, 4];
        keyboard.Files[15] = [0x10, 0, 3, 0, .. U16(28001), .. U16(28002), .. U16(28003)];
        keyboard.Files[28001] = Profile("Everyday", assignmentMap: 28101, lightingList: 28102, afterName: 28103);
        keyboard.Files[28002] = Profile("Café 日本", assignmentMap: 0, lightingList: 28102, afterName: 0);
        keyboard.Files[28003] = Profile("Games", assignmentMap: 0, lightingList: 0, afterName: 0);
        keyboard.Files[28101] =
        [
            0x75, 0, 2, 0,
            4, 1, 0, 0, .. U16(31200), 0, 0, 0, 0, 0, 0,
            5, 2, 0, 0, .. U16(0), 0, 0, 0, 0, 0, 0, 0, 0, .. U16(31201), 0, 0, 0, 0, 0, 0,
        ];
        keyboard.Files[28102] = [0x69, 0x6c, 2, 0, 0, 0, .. U16(31300), 0, 0, .. U16(31301)];
        keyboard.Files[28103] = [];
        keyboard.Files[29500] = [.. Enumerable.Range(0, 200).Select(i => (byte)i)]; // nothing refers to it
        foreach (ushort id in (ushort[])[31200, 31201, 31300, 31301])
        {
            keyboard.Files[id] = [(byte)id, 0xaa, 0xbb];
        }

        keyboard.Properties[0x0001] = [0xe8, 3, 0, 0];
        keyboard.Properties[0x0003] = [1, 0, 0, 0];
        keyboard.Properties[0x0013] = [2, 0, 70, 0];
        keyboard.Properties[0x0180] = [1, 0, 0, 0];
        return keyboard;
    }

    /// <summary>Complete made-up profiles, for showing in the app.</summary>
    public static SimulatedKeyboard WithSampleProfiles(bool hasOtherProgram = false, TimeSpan replyDelay = default, KeyboardModel? model = null)
    {
        var keyboard = new SimulatedKeyboard { Model = model ?? KeyboardModel.Clipper, HasOtherProgram = hasOtherProgram, ReplyDelay = replyDelay };
        SampleProfiles.AddTo(keyboard);
        return keyboard;
    }

    /// <summary>Holds what a backup holds, for trying something before doing it to a real keyboard.</summary>
    public static SimulatedKeyboard FromBackup(Backup backup)
    {
        var keyboard = new SimulatedKeyboard { Model = backup.Model };
        foreach ((ushort id, byte[] contents) in backup.Files)
        {
            keyboard.Files[id] = [.. contents];
        }

        foreach ((ushort id, byte[] value) in backup.Properties.Where(p => p.Key != SavePrecautions.FreeSpaceProperty)) // worked out from the files
        {
            keyboard.Properties[id] = [.. value];
        }

        return keyboard;
    }

    /// <summary>Gives the active profile six layers, as Corsair's software allows. The first is animated and has no colours of its own.</summary>
    public void UseSixLayers()
    {
        ushort profile = FileReferences.ProfileIds(Files[FileReferences.ProfileListId])[KeyboardSettings.Read(Properties).ActiveProfile ?? 0];
        const ushort List = 28900;
        for (ushort i = 1; i <= 6; i++)
        {
            byte key = (byte)(29 + i); // 1 to 6
            Files[(ushort)(List + i)] = i == 1 ? [0x4c, 0xb9, 0, 4, 4, 0, 0, 1, key] : [0x7e, 0x20, 1, 0, 0, 0, 1, 0xff, 0, (byte)(40 * i), 0xff, 1, key];
        }

        Files[List] = [0x69, 0x6c, 6, 0, .. Enumerable.Range(1, 6).SelectMany(i => (byte[])[8, 0, .. U16((ushort)(List + i))])];
        U16(List).CopyTo(Files[profile], 12);
    }

    /// <summary>
    /// Makes it stop answering once, halfway through replacing a profile. The next connection counts as made after the keyboard was
    /// unplugged and plugged in again, because nobody can do that to a simulated one.
    /// </summary>
    public void FreezeDuringNextSave()
    {
        HashSet<ushort> profiles = [.. FileReferences.ProfileIds(Files[FileReferences.ProfileListId])];
        ushort open = 0;
        Fault = (_, request) =>
        {
            if (request[3] == Command.Open)
            {
                open = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(5));
            }

            if (request[3] != Command.BeginWrite || !profiles.Contains(open))
            {
                return SimulatedFault.None;
            }

            Fault = null;
            _restartsWhenOpened = true;
            return SimulatedFault.Freezes;
        };
    }

    /// <summary>Unplugs it, and plugs it in again after a while. Like a real one, it does not answer at once then.</summary>
    /// <param name="unanswered">How many requests get no answer.</param>
    public async Task ReplugAsync(TimeSpan away, int unanswered)
    {
        IsConnected = false;
        await Task.Delay(away).ConfigureAwait(false);
        Fault = (_, _) => unanswered-- > 0 ? SimulatedFault.Unanswered : SimulatedFault.None;
        IsConnected = true;
    }

    /// <summary>As if an app that followed its keys was ended by force. Then it seems not to answer.</summary>
    public void LeaveReadingsOn() => ReadingItem = ReadingsGuard.Readings;

    /// <summary>What Fn+Q to Fn+T do on a real one.</summary>
    public void SwitchProfile(int position) => Properties[KeyboardSettings.ActiveProfileProperty] = [(byte)position, 0, 0, 0];

    /// <summary>A real keyboard may restart when it gets a new polling rate.</summary>
    internal bool RestartsForUsb { get; set; }

    /// <summary>Lets time pass. After 120 ticks without a command it ends the session and goes back to normal mode.</summary>
    internal void Wait(int ticks)
    {
        IdleTicks += ticks;
        if (IdleTicks < 120 || ActiveSession is null)
        {
            return;
        }

        LeaveSession();
        if (Properties.GetValueOrDefault(ModeProperty) is [SaveGuard.SoftwareMode, ..])
        {
            Properties[ModeProperty] = [SaveGuard.NormalMode, 0, 0, 0];
            ReturnToNormalMode();
        }
    }

    internal void LeaveSession()
    {
        IsFileStuck |= IsFileOpen;
        IsFileOpen = false;
        ActiveSession = null;
    }

    internal override bool IsSimulated => true;

    public override bool IsPresent() => IsConnected;

    internal static byte[] Profile(string name, ushort assignmentMap, ushort lightingList, ushort afterName)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        byte[] profile = new byte[32 + nameBytes.Length + 1 + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(profile.AsSpan(6), assignmentMap);
        BinaryPrimitives.WriteUInt16LittleEndian(profile.AsSpan(12), lightingList);
        profile[30] = (byte)nameBytes.Length;
        nameBytes.CopyTo(profile, 32);
        BinaryPrimitives.WriteUInt16LittleEndian(profile.AsSpan(33 + nameBytes.Length + 6), afterName);
        return profile;
    }

    /// <summary>Counts the files of every listed profile as loaded, which is stricter than the real keyboard is known to be.</summary>
    internal void Load()
    {
        HashSet<ushort> files = UsedFiles();
        _neverThere = [.. files.Except(Files.Keys)]; // the made-up profiles refer to some files that never existed
        files.IntersectWith(Files.Keys);
        Loaded = files;
        LoadsOfFilesFromNames += FileReferences.ProfileIds(Files.GetValueOrDefault(FileReferences.ProfileListId) ?? []).Select(id => Files.GetValueOrDefault(id) ?? [])
            .Count(profile => !FileReferences.HasFourthReferenceAfterName(profile) && FileReferences.NameAsFileId(profile) is { } id && Files.ContainsKey(id));
        LoadLighting();
    }

    internal void ReturnToNormalMode()
    {
        if (UsedFiles().Except(Files.Keys).Except(_neverThere).Any())
        {
            ReturnsWithMissingFiles++;
        }

        Load();
    }

    /// <summary>
    /// Found by running the firmware in an emulator, and not confirmed on a real keyboard: it has six slots for layers and clears only
    /// five. The first of six layers is in the slot that is missed, and keeps running with the memory of the next profile.
    /// </summary>
    private void LoadLighting()
    {
        const int Missed = 5;
        List<byte[]?> layers = ActiveLayers();
        LayersLeftOut += layers.Count(layer => !LightingLimits.IsShown(layer, Model));
        LoadsOfTooManyLayers += layers.Count > LightingLimits.MaxLayers ? 1 : 0;
        Array.Clear(_layerSlots, 0, Missed);
        if (_layerSlots[Missed] is { } leftover && !LightingLimits.HasColours(leftover) && layers.Count > 0 && LightingLimits.HasColours(layers[0]))
        {
            IsFrozen = true;
            return;
        }

        int count = Math.Min(layers.Count, _layerSlots.Length);
        for (int i = 0; i < count; i++)
        {
            _layerSlots[count - 1 - i] = layers[i] ?? [];
        }
    }

    /// <summary>What property 62 says: about 4 KB for every file, and 1 MiB in all.</summary>
    internal byte[] FreeSpace() =>
        BitConverter.GetBytes(Model.StorageSize - (Files.Values.Sum(file => SavePrecautions.BlocksFor(file.Length, Model)) * SavePrecautions.BlockSize));

    private HashSet<ushort> UsedFiles()
    {
        var files = new HashSet<ushort>();
        foreach (ushort id in FileReferences.ProfileIds(Files.GetValueOrDefault(FileReferences.ProfileListId) ?? []))
        {
            byte[] profile = Files.GetValueOrDefault(id) ?? [];
            files.UnionWith([id, .. FileReferences.ProfileReferences(profile), .. Layers(profile)]);
            files.UnionWith(FileReferences.AssignmentMapId(profile) is { } actions ? FileReferences.ActionFileIds(Files.GetValueOrDefault(actions) ?? []) : []);
        }

        return files;
    }

    private IReadOnlyList<ushort> Layers(byte[] profile) =>
        FileReferences.LightingListId(profile) is { } lighting ? FileReferences.LightingEffectIds(Files.GetValueOrDefault(lighting) ?? []) : [];

    private List<byte[]?> ActiveLayers()
    {
        IReadOnlyList<ushort> profiles = FileReferences.ProfileIds(Files.GetValueOrDefault(FileReferences.ProfileListId) ?? []);
        int active = KeyboardSettings.Read(Properties).ActiveProfile ?? 0;
        byte[] profile = active < profiles.Count ? Files.GetValueOrDefault(profiles[active]) ?? [] : [];
        byte[] list = FileReferences.LightingListId(profile) is { } id ? Files.GetValueOrDefault(id) ?? [] : [];
        return [.. FileReferences.LightingLayers(list).Select(layer => Files.GetValueOrDefault(layer))];
    }

    internal override IHidTransport Open() => OpenSimulated();

    internal SimulatedTransport OpenSimulated()
    {
        if (!IsConnected)
        {
            throw new KeyboardNotFoundException();
        }

        if (_restartsWhenOpened)
        {
            _restartsWhenOpened = false;
            Restart();
        }

        return new SimulatedTransport(this);
    }

    internal void Restart()
    {
        Loaded = null;
        IsFrozen = false;
        (IsFileOpen, IsFileStuck, ActiveSession, ReadingItem) = (false, false, null, null);
        Array.Clear(_layerSlots);
        if (Properties.ContainsKey(ModeProperty))
        {
            Properties[ModeProperty] = [SaveGuard.NormalMode, 0, 0, 0]; // it always starts in normal mode
        }
    }

    private static double MadeUpDepth(byte key) => 1.9 * (1 - Math.Cos(2 * Math.PI * Stopwatch.GetElapsedTime(0).TotalSeconds / (1.5 + (0.1 * (key % 16)))));

    private static byte[] U16(ushort value) => [(byte)value, (byte)(value >> 8)];
}
