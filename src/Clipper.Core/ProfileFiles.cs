using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Finds which files the stored profiles use, and gives the files of a new version their numbers.</summary>
internal sealed class ProfileFiles(Func<ushort, byte[]?> read)
{
    /// <summary>
    /// A bank with no file that is in use, and the files there that are left from saves that were cut off. A bank without any comes first,
    /// because the keyboard can also open a number that is no file at all (docs/firmware.md), which must not be written or deleted.
    /// </summary>
    public (ushort Bank, List<ushort> Leftovers) FreeBank(IReadOnlySet<ushort> inUse)
    {
        (ushort Bank, List<ushort> Leftovers)? first = null;
        for (int i = 0; i < SaveGuard.BankCount; i++)
        {
            ushort bank = (ushort)(SaveGuard.FirstOwnId + (SaveGuard.BankSize * i));
            if (inUse.Any(id => id >= bank && id < bank + SaveGuard.BankSize))
            {
                continue;
            }

            List<ushort> leftovers = [.. Enumerable.Range(bank, SaveGuard.BankSize).Select(id => (ushort)id).Where(id => read(id) is not null)];
            if (leftovers.Count == 0)
            {
                return (bank, leftovers);
            }

            first ??= (bank, leftovers);
        }

        return first ?? throw new KeyboardException("There is no free place for the profile's files.");
    }

    /// <summary>Every file a profile refers to.</summary>
    public List<ushort> Of(byte[] profile)
    {
        var ids = new List<ushort>(FileReferences.ProfileReferences(profile));
        byte[]? lighting = FileReferences.LightingListId(profile) is { } lightingId ? read(lightingId) : null;
        byte[]? actions = FileReferences.AssignmentMapId(profile) is { } actionsId ? read(actionsId) : null;
        ids.AddRange(lighting is null ? [] : FileReferences.LightingEffectIds(lighting));
        ids.AddRange(actions is null ? [] : FileReferences.ActionFileIds(actions));
        return [.. ids.Distinct()];
    }

    /// <summary>The other profiles, and every file they refer to.</summary>
    public List<ushort> OfOthers(byte[] list, ushort profileId)
    {
        var ids = new List<ushort>();
        foreach (ushort other in FileReferences.ProfileIds(list).Where(id => id != profileId))
        {
            ids.Add(other);
            ids.AddRange(Of(ReadProfile(other)));
        }

        return ids;
    }

    /// <param name="wanted">A new version, whose name counts as well.</param>
    public HashSet<ushort> NumbersInNames(byte[] list, StoredProfile wanted) =>
        [.. FileReferences.ProfileIds(list).Select(ReadProfile).Append(wanted.Raw).Select(FileReferences.NameAsFileId).OfType<ushort>()];

    /// <summary>
    /// For changes that don't replace a profile: each makes the keyboard load the profile in use, and one with too many layers, now or
    /// earlier, can freeze it then.
    /// </summary>
    public void RequireFewLayers(byte[] list)
    {
        foreach (ushort id in FileReferences.ProfileIds(list))
        {
            byte[]? lighting = FileReferences.LightingListId(ReadProfile(id)) is { } lightingId ? read(lightingId) : [];
            if (lighting is null)
            {
                throw new KeyboardException("The lighting stored on the keyboard could not be read.");
            }

            if (FileReferences.LightingLayers(lighting).Count > LightingLimits.MaxLayers)
            {
                throw new KeyboardException($"A profile on the keyboard has more than {LightingLimits.MaxLayers} lighting layers, which can freeze the keyboard. Change its lighting and save it first.");
            }
        }
    }

    /// <summary>New files avoid the number in the name. A file that is already there and stays can only be avoided with another name.</summary>
    public void CheckName(byte[] profile, HashSet<ushort> goingAway)
    {
        if (!FileReferences.HasFourthReferenceAfterName(profile) && FileReferences.NameAsFileId(profile) is { } id && !goingAway.Contains(id) && read(id) is not null)
        {
            throw new KeyboardException("The keyboard would mix up this profile's name with one of its files. Change the seventh or eighth letter of the name.");
        }
    }

    /// <summary>Gives every file a number in the bank. Equal small files are stored once, and unchanged ones stay where they are.</summary>
    public static (List<(ushort Id, byte[] Bytes)> Files, byte[] Profile) LayOut(
        StoredProfile wanted, ushort bank, HashSet<ushort> forbidden, DateTimeOffset now, ReusableFiles? reusable = null)
    {
        var free = new Queue<ushort>(Enumerable.Range(bank, SaveGuard.BankSize).Select(id => (ushort)id).Except(forbidden));
        var files = new List<(ushort Id, byte[] Bytes)>();
        var shared = new Dictionary<string, ushort>();
        byte[] profile = [.. wanted.Raw];
        foreach (StoredPart part in wanted.Parts)
        {
            if (part.What == "lighting list" && part.Files.Count > LightingLimits.MaxLayers)
            {
                throw new KeyboardException($"The keyboard can only have {LightingLimits.MaxLayers} colours or layers.");
            }

            byte[] bytes = [.. part.Bytes];
            foreach (SubFile file in part.Files)
            {
                string key = Convert.ToHexString(file.Bytes);
                if (!shared.TryGetValue(key, out ushort id))
                {
                    shared[key] = id = reusable?.FindShared(file.Bytes) ?? Put(file.Bytes);
                }

                BitConverter.GetBytes(id).CopyTo(bytes, file.At);
            }

            BitConverter.GetBytes(reusable?.FindPart(part.At, profile, bytes) ?? Put(bytes)).CopyTo(profile, part.At);
        }

        if (profile.Length > Frame.BytesInFirstWrite(wanted.Layout.Model))
        {
            throw new KeyboardException("The profile name is too long to write safely.");
        }

        BitConverter.GetBytes((uint)now.ToUnixTimeSeconds()).CopyTo(profile, 2);
        return (files, profile);

        ushort Put(byte[] bytes)
        {
            if (bytes.Length > SaveGuard.MaxFileLength)
            {
                throw new KeyboardException("A part of the profile, such as a macro, is too long for the keyboard.");
            }

            if (!free.TryDequeue(out ushort id))
            {
                throw new KeyboardException("The profile has too many files.");
            }

            files.Add((id, bytes));
            return id;
        }
    }

    private byte[] ReadProfile(ushort id) => read(id) ?? throw new KeyboardException("Not all profiles could be read.");
}
