using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <summary>Does something to a simulated copy of the keyboard before it is offered for the real one. It has no access to the real one.</summary>
internal static class Rehearsal
{
    /// <param name="folder">For its own files. It is gone afterwards.</param>
    /// <exception cref="KeyboardException">It didn't work, so it must not be done to the keyboard.</exception>
    public static void DeleteAndCreate(Backup backup, StoredProfile profile, string folder)
    {
        SimulatedKeyboard copy = SimulatedKeyboard.FromBackup(backup);
        copy.SwitchProfile(0);
        try
        {
            var saver = new ProfileListSaver(copy, Path.Combine(folder, "Saves"), new UnfinishedSaves(Path.Combine(folder, "Unfinished")), () => []);
            byte[] list = backup.Files[FileReferences.ProfileListId];
            ushort id = FileReferences.ProfileIds(list)[^1];
            Do(ProfileListChange.Delete(list, id, backup.Files[id]));
            Do(ProfileListChange.Create(Read().Files[FileReferences.ProfileListId], profile));
            KeyboardInfo info = Read();
            if (Guide.Find(info.Files, Guide.LayoutOf(info), FileReferences.ProfileIds(info.Files[FileReferences.ProfileListId])[^1]) is not { } now || !Guide.IsSame(now, profile))
            {
                throw new KeyboardException("On a simulated copy of your keyboard the profile didn't come back the same. Nothing was written.");
            }

            void Do(ProfileListChange change)
            {
                ListResult result = saver.Save(new ListApproval(change));
                if (!result.IsDone || result.Problem is not null)
                {
                    throw new KeyboardException($"This didn't work on a simulated copy of your keyboard, so nothing was written: {result.Problem ?? result.Outcome.ToString()}");
                }
            }
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        KeyboardInfo Read()
        {
            using KeyboardSession session = KeyboardSession.Start(copy);
            return KeyboardInfo.Read(session);
        }
    }
}
