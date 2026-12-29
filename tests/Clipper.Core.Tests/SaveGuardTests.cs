using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>What the last check before sending lets through while saving. None of this reaches even a simulated keyboard.</summary>
public class SaveGuardTests
{
    private const ushort Bank = 29600, ProfileId = 28100;

    private readonly SaveGuard _guard = MakeGuard();

    [Fact]
    public void ModeCanOnlyBeOneOrTwo()
    {
        for (int value = 0; value <= 0xff; value++)
        {
            Assert.Equal(value is 1 or 2, Allows(MakeGuard(), Command.Set, 3, 0, (byte)value, 0, 0, 0));
        }

        Assert.False(Allows(_guard, Command.Set, 3, 0, 1, 1, 0, 0));
        Assert.False(Allows(_guard, Command.Set, 3, 0, 2, 0, 0, 1));
        Assert.False(Allows(_guard, Command.Set, 3, 0, 1, 0, 0, 0, 1));
        for (int property = 0; property <= 0x200; property++)
        {
            Assert.Equal(property == 3, Allows(_guard, Command.Set, (byte)property, (byte)(property >> 8), 1, 0, 0, 0));
        }
    }

    [Fact]
    public void SoftwareModeCanOnlyBeSetOnce()
    {
        Assert.True(Allows(_guard, Command.Set, 3, 0, 2, 0, 0, 0));
        Assert.False(Allows(_guard, Command.Set, 3, 0, 2, 0, 0, 0));
        Assert.True(Allows(_guard, Command.Set, 3, 0, 1, 0, 0, 0));
        Assert.True(Allows(_guard, Command.Set, 3, 0, 1, 0, 0, 0));
    }

    [Fact]
    public void OnlyFilesInTheChosenBankCanBeCreatedOrWritten()
    {
        for (int id = 0; id <= ushort.MaxValue; id++)
        {
            bool isInBank = id is >= Bank and < Bank + 100;
            Assert.Equal(isInBank, Allows(_guard, Command.Create, (byte)id, (byte)(id >> 8)));
            Assert.Equal(isInBank, CanStart(_guard, (ushort)id, 1, 0x30));
        }
    }

    [Fact]
    public void AFileMustBeOpenAndOnlyAsLongAsAnnounced()
    {
        Assert.False(Allows(_guard, Command.BeginWrite, 0, 1, 0, 0, 0, 0x30));
        Open(_guard, Bank);
        Assert.False(Allows(_guard, Command.WriteMore, 0, 1));
        Assert.False(Allows(_guard, Command.BeginWrite, 1, 1, 0, 0, 0, 0x30)); // another channel
        Assert.False(Allows(_guard, Command.BeginWrite, 0, 0, 0, 0, 0));
        Assert.True(Allows(_guard, Command.BeginWrite, 0, 60, 0, 0, 0, 0x30));
        Assert.True(Allows(_guard, Command.WriteMore, 0, 1));
        Assert.False(Allows(_guard, Command.WriteMore, 0, 1));
        Assert.True(Allows(_guard, Command.BeginWrite, 0, 60, 0, 0, 0, 0x30));
        _guard.Observe(Request(Command.Unbind, 1, 0));
        Assert.False(Allows(_guard, Command.WriteMore, 0, 1));
    }

    [Fact]
    public void TheProfileFileIsLockedUntilItWasChecked()
    {
        Assert.False(CanStart(_guard, ProfileId, 48, 0x1e, 0xf1));
        _guard.IsProfileUnlocked = true;
        Assert.True(CanStart(_guard, ProfileId, 48, 0x1e, 0xf1));
        Assert.True(CanStart(_guard, ProfileId, 55, 0x1e, 0xf1));
        Assert.False(CanStart(_guard, ProfileId, 56, 0x1e, 0xf1));
        Assert.False(CanStart(_guard, ProfileId, 48, 0x30, 0));
        Assert.False(CanStart(_guard, 28000, 48, 0x1e, 0xf1));
        Assert.False(CanStart(_guard, 15, 14, 0x1e, 0xf1));
    }

    [Fact]
    public void LightingListsHaveOneToFiveLayers()
    {
        for (int count = 0; count <= 0xff; count++)
        {
            Assert.Equal(count is >= 1 and <= 5, CanStart(_guard, Bank, (ushort)(4 + (4 * count)), 0x69, 0x6c, (byte)count, 0));
        }

        Assert.False(CanStart(_guard, Bank, 4 + (4 * 6), 0x69, 0x6c, 5, 0)); // longer than it says
        Assert.False(CanStart(_guard, Bank, 24, 0x69, 0x6c, 5, 1));
    }

    [Fact]
    public void OnlyOwnFilesThatWereReleasedCanBeDeleted()
    {
        Assert.False(Allows(_guard, Command.Delete, Low(29501), High(29501)));
        Assert.Throws<InvalidOperationException>(() => _guard.AllowDeleting([29501])); // the old profile still needs them
        _guard.IsProfileReplaced = true;
        _guard.AllowDeleting([29501, 28000, 15, 30500]);
        Assert.True(Allows(_guard, Command.Delete, Low(29501), High(29501)));
        Assert.All((ushort[])[28000, 15, 30500, 29502], id => Assert.False(Allows(_guard, Command.Delete, Low(id), High(id))));
    }

    [Fact]
    public void TheListOfProfilesCanNeverBeWritten()
    {
        byte[] list = [0, 0, 2, 0, 0x60, 0x6d, 0xc4, 0x6d];
        foreach (bool isUnlocked in (bool[])[false, true])
        {
            (_guard.IsProfileUnlocked, _guard.IsProfileReplaced) = (isUnlocked, isUnlocked);
            Assert.False(CanStart(_guard, FileReferences.ProfileListId, 8, list));
            Assert.False(CanStart(_guard, FileReferences.ProfileListId, 48, 0x1e, 0xf1));
            Assert.False(Allows(_guard, Command.WriteMore, 0, 1));
            Assert.False(Allows(_guard, Command.Create, 15, 0));
            Assert.False(Allows(_guard, Command.Delete, 15, 0));
        }
    }

    [Fact]
    public void NoOtherCommandIsAllowed()
    {
        byte[] known = [Command.Set, Command.Create, Command.Delete, Command.BeginWrite, Command.WriteMore];
        for (int command = 0; command <= 0xff; command++)
        {
            Assert.True(known.Contains((byte)command) || !Allows(_guard, (byte)command, 0, 0));
        }
    }

    [Theory]
    [InlineData(29400)]
    [InlineData(29550)]
    [InlineData(30500)]
    [InlineData(29500)] // in use
    public void OnlyAFreeBankOfItsOwnCanBeChosen(ushort bank) =>
        Assert.Throws<ArgumentException>(() => new SaveGuard(MakeBackup(), bank, ProfileId, new HashSet<ushort> { ProfileId, 29599 }));

    [Fact]
    public void ThereIsNoGuardWithoutABackup() =>
        Assert.Throws<ArgumentNullException>(() => new SaveGuard(null!, Bank, ProfileId, new HashSet<ushort> { ProfileId }));

    [Fact]
    public void RefusesLongFilesAndForbiddenNumbers()
    {
        var guard = new SaveGuard(MakeBackup(), Bank, ProfileId, new HashSet<ushort> { ProfileId }, new HashSet<ushort> { Bank });
        Assert.False(guard.Allows(Request(Command.Create, BitConverter.GetBytes(Bank))));
        Assert.True(guard.Allows(Request(Command.Create, BitConverter.GetBytes((ushort)(Bank + 1)))));

        guard.Observe(Request(Command.Open, [0, .. BitConverter.GetBytes(Bank)]));
        Assert.False(guard.Allows(Request(Command.BeginWrite, [0, .. BitConverter.GetBytes(10)])));
        guard.Observe(Request(Command.Open, [0, .. BitConverter.GetBytes((ushort)(Bank + 1))]));
        Assert.True(guard.Allows(Request(Command.BeginWrite, [0, .. BitConverter.GetBytes(4096)])));
        Assert.False(guard.Allows(Request(Command.BeginWrite, [0, .. BitConverter.GetBytes(4097)])));

        static byte[] Request(byte command, byte[] data)
        {
            byte[] request = new byte[64];
            (request[1], request[3]) = (1, command);
            data.CopyTo(request, 4);
            return request;
        }
    }

    internal static SaveGuard MakeGuard() => new(MakeBackup(), Bank, ProfileId, new HashSet<ushort> { ProfileId, 29501 });

    private static VerifiedBackup MakeBackup()
    {
        string folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
        try
        {
            var keyboard = SimulatedKeyboard.WithSampleProfiles();
            using KeyboardSession session = KeyboardSession.Start(keyboard);
            return VerifiedBackup.Create(session, folder, ProfileId, keyboard.Files[ProfileId], null);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static byte Low(ushort id) => (byte)id;

    private static byte High(ushort id) => (byte)(id >> 8);

    private static void Open(SaveGuard guard, ushort id) => guard.Observe(Request(Command.Open, 0, Low(id), High(id)));

    private static bool CanStart(SaveGuard guard, ushort id, ushort length, params byte[] contents)
    {
        Open(guard, id);
        return Allows(guard, Command.BeginWrite, [0, Low(length), High(length), 0, 0, .. contents]);
    }

    private static bool Allows(SaveGuard guard, byte command, params byte[] data) => guard.Allows(Request(command, data));

    private static byte[] Request(byte command, params byte[] data)
    {
        byte[] request = new byte[64];
        (request[1], request[3]) = (1, command);
        data.CopyTo(request, 4);
        return request;
    }
}
