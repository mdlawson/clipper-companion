using Tombo.Core;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>Saving to the keyboard. Each method here that saves needs an approval, and only the page makes one, after asking.</summary>
public sealed partial class MainViewModel
{
    /// <summary>What saving the selected profile would write, or null when it can't be saved. The page shows it and asks.</summary>
    public PlannedSave? PlanSave()
    {
        if (_opened is not null || SelectedId is not { } id || Viewer.Edits is not { } edits || !CanSaveToKeyboard)
        {
            return null;
        }

        try
        {
            return new PlannedSave(id, edits.Original.Raw, edits.Original, edits.Build());
        }
        catch (InvalidDataException e)
        {
            Result.Say("Not saved", $"{e.Message} Nothing was changed on the keyboard.", BackupOutcome.Failed);
            return null;
        }
    }

    /// <summary>Saves to the keyboard what the person has just agreed to. Only the page calls this, after asking.</summary>
    public async Task SaveToKeyboardAsync(SaveApproval approval)
    {
        ushort id = approval.ProfileId;
        if (_opened is not null || SelectedId != id || State != ConnectionState.Connected || IsSaving)
        {
            Result.Say("Not saved", "The keyboard or the profile on show changed meanwhile. Nothing was changed on the keyboard. Try again.", BackupOutcome.Failed);
            return;
        }

        SaveResult result = await SaveAsync("Saving the profile", (progress, known) => _saver.Save(approval, progress, known), saved =>
        {
            if (saved.IsSaved)
            {
                _onKeyboard?.Forget(id);
            }
        });

        _unplug.StartAgain(leavesLayer: approval.IsFreezeAccepted && result.Outcome != SaveOutcome.NothingWritten);
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else
        {
            Result.Say(SaveMessages.For(result, approval.Wanted.Name)); // it need not wait for the refresh
            await RefreshCommand.ExecuteAsync(null);
        }

        Result.Say(SaveMessages.For(result, approval.Wanted.Name));
        _unplug.Expect(result.IsFrozen || result.IsModeUncertain ? Result.Detail : null, result.IsFrozen || State == ConnectionState.NotConnected);
    }

    /// <summary>
    /// Plans to save the version from before a save that was cut off. It goes into the editor first, unless the stored profile is so damaged
    /// that it can only be replaced as a whole. Null when that isn't possible, or when the keyboard already has the old version.
    /// </summary>
    public async Task<PlannedSave?> PlanOldVersionAsync()
    {
        if (_opened is not null || IsSaving || SelectedId is not { } id || _onKeyboard is not { } connected || _saver.Unfinished.Find(id, connected.Model) is not { } unfinished)
        {
            return null;
        }

        try
        {
            StoredProfile old = await Task.Run(() =>
            {
                Backup backup = Backup.Parse(File.ReadAllText(unfinished.BackupPath));
                return StoredProfile.ReadAll(backup.Files, KeyboardSettings.Read(backup.Properties).LayoutOf(backup.Model)).FirstOrDefault(p => p.Id == id).Profile
                    ?? throw new InvalidDataException("The backup does not have this profile in a form that can be edited.");
            });
            Files.Error = "";
            if (SelectedId != id || IsSaving || State != ConnectionState.Connected || _onKeyboard is not { } source || source.Model != connected.Model)
            {
                return null; // something else happened meanwhile
            }

            if (!source.IsEditable(id))
            {
                return source.StoredFileOf(id) is { } stored ? new PlannedSave(id, stored, null, old) : null;
            }

            ProfileDocument document = old.Document;
            Viewer.Change(edits => edits.Open(document));
            if (Viewer.EditProblem.Length > 0)
            {
                return null; // the page shows why
            }

            if (Viewer.Edits is { IsChanged: false })
            {
                KeepCurrent(); // the old version is what the keyboard has
                return null;
            }

            return PlanSave();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Files.Error = e.Message;
            return null;
        }
    }

    /// <summary>Saves the settings that the person has just agreed to. Only the page calls this, after asking.</summary>
    public async Task SaveSettingsAsync(SettingsApproval approval)
    {
        if (_opened is not null || Settings.Edits?.Original != approval.Before || State != ConnectionState.Connected || IsSaving)
        {
            Result.Say("Not saved", "The keyboard changed meanwhile. Nothing was changed on the keyboard. Try again.", BackupOutcome.Failed);
            return;
        }

        SettingsResult result = await SaveAsync("Saving the settings", (progress, known) => _settingsSaver.Save(approval, progress, known), saved =>
        {
            if (saved.Outcome == SettingsOutcome.Saved)
            {
                _onKeyboard?.ForgetSettings();
            }
        });

        _unplug.StartAgain();
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else if (result.MayRestart)
        {
            await RefreshAfterRestartAsync();
        }
        else
        {
            await RefreshCommand.ExecuteAsync(null);
        }

        Result.Say(SaveMessages.For(result));
        BoardSettings? now = State == ConnectionState.Connected ? _onKeyboard?.SettingsEdits.Original.Board : null, wanted = approval.Board;
        if (result.MayRestart && (now is null || (wanted?.PollingRate is { } rate && now.PollingRate != rate) || (wanted?.Controller is { } mode && now.Controller != mode)))
        {
            string what = wanted?.Controller is { } controller && controller != approval.Before.Board?.Controller ? "controller setting" : "polling rate";
            Result.Say(State == ConnectionState.Connected
                ? ($"The {what} did not change", $"The other settings were saved.\n{Result.Detail}", BackupOutcome.SavedWithProblems)
                : ($"Check the {what}", $"The keyboard restarted for its new {what} and did not come back. Unplug it and plug it in again to see whether it was saved.", BackupOutcome.SavedWithProblems));
        }

        _unplug.Expect(result.IsFrozen || result.IsModeUncertain ? Result.Detail : null, result.IsFrozen || State == ConnectionState.NotConnected);
    }

    /// <summary>The keyboard can take some seconds to come back.</summary>
    private async Task RefreshAfterRestartAsync()
    {
        const int Tries = 20;
        await Task.Delay(1500);
        for (int i = 0; i < Tries; i++)
        {
            await RefreshCommand.ExecuteAsync(null);
            if (State == ConnectionState.Connected)
            {
                return;
            }

            await Task.Delay(500);
        }
    }

    /// <summary>What creating, copying, deleting, moving or choosing a profile would do. The page shows it and asks.</summary>
    public PlannedListChange PlanListChange(ListChangeKind kind) =>
        ListChangePlanner.Plan(kind, State == ConnectionState.Connected && !IsSaving ? _onKeyboard : null, _opened, _entries, SelectedIndex, Viewer.Edits, _listSaver);

    /// <summary>Creates, deletes, moves or uses the profile that the person has just agreed to. Only the page calls this, after asking.</summary>
    /// <returns>The number of the new profile when one was created and read again, or else null.</returns>
    public async Task<ushort?> SaveListAsync(ListApproval approval, string name)
    {
        ushort? created = null;
        if (State != ConnectionState.Connected || IsSaving)
        {
            Result.Say("Not changed", "The keyboard changed meanwhile. It still has the same profiles. Try again.", BackupOutcome.Failed);
            return null;
        }

        bool isDeleted = approval.Change.DeletedId is not null, isCreated = approval.Change.NewProfile is not null;
        string working = isDeleted ? "Deleting the profile" : isCreated ? "Creating the profile" : approval.Change.UsedId is not null ? "Switching to the profile" : "Moving the profile";
        int place = SelectedIndex;
        ListResult result = await SaveAsync(working, (progress, known) => _listSaver.Save(approval, progress, known));

        _unplug.StartAgain();
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else if (result is { Outcome: ListOutcome.Done, IsModeUncertain: false, Problem: null } && approval.Change.UsedId is { } used && _onKeyboard is { } source)
        {
            source.SwitchTo(FileReferences.ProfileIds(approval.Change.List).ToList().IndexOf(used)); // nothing else changed
            ShowEdits();
        }
        else
        {
            if (result.IsDone && approval.Change.DeletedId is { } deleted)
            {
                await Games.ForgetProfileAsync(deleted); // its number may be given to a new profile
            }

            HashSet<ushort> before = [.. FileReferences.ProfileIds(approval.Change.List)];
            await RefreshCommand.ExecuteAsync(null);
            created = result.IsDone && isCreated ? _onKeyboard?.Entries.Select(entry => (ushort?)entry.FileId).FirstOrDefault(id => !before.Contains(id!.Value)) : null;
            if (result.IsDone && (isDeleted || isCreated) && _opened is null && _entries.Count > 0)
            {
                SelectedIndex = isDeleted ? Math.Clamp(place - 1, 0, _entries.Count - 1) : _entries.Count - 1;
            }
        }

        Result.Say(SaveMessages.For(result, name, approval.Change));
        _unplug.Expect(result.IsFrozen || result.IsModeUncertain ? Result.Detail : null, result.IsFrozen || State == ConnectionState.NotConnected);
        return created;
    }

    /// <summary>What every save has in common: nothing else talks to the keyboard meanwhile, and its progress is shown.</summary>
    /// <param name="step">What is shown after the backup.</param>
    /// <param name="then">Done before anything else can use the keyboard again.</param>
    private async Task<T> SaveAsync<T>(string step, Func<IProgress<BackupProgress>, IReadOnlyDictionary<ushort, byte[]>?, T> save, Action<T>? then = null)
    {
        await _keyboardLock.WaitAsync();
        try
        {
            Result.Close();
            BackupPercent = 0;
            BackupStep = "Saving";
            IsSaving = Viewer.IsBusy = true;
            ShowEdits();
            IReadOnlyDictionary<ushort, byte[]>? known = _onKeyboard?.Files;
            var progress = new Progress<BackupProgress>(p =>
            {
                ShowProgress(p);
                BackupStep = p.Fraction >= 1 ? step : $"Backup first: {BackupStep.ToLowerInvariant()}";
            });
            T result = await Task.Run(() => save(progress, known));
            await PruneBackupsAsync();
            then?.Invoke(result);
            return result;
        }
        finally
        {
            IsSaving = Viewer.IsBusy = false;
            _keyboardLock.Release();
        }
    }

    private Task PruneBackupsAsync() => Task.Run(() =>
    {
        try
        {
            _store.Prune();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then there are a few more until the next save.
        }
    });
}
