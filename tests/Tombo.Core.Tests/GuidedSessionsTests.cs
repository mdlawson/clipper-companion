using Tombo.Core.Simulation;
using Tombo.Formats;
using Tombo.GuidedTest;

namespace Tombo.Core.Tests;

/// <summary>Sessions 2 to 5 of the guided test.</summary>
public sealed class GuidedSessionsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;

    public static TheoryData<string, int, int> Faults()
    {
        var data = new TheoryData<string, int, int>();
        foreach (string fault in (string[])["Refused", "Unanswered", "ReplyLost", "UnpluggedBefore", "UnpluggedAfter", "Freezes"])
        {
            data.Add(fault, 2, 3);
            data.Add(fault, 3, 3);
            data.Add(fault, 3, 5);
            data.Add(fault, 6, 3);
            data.Add(fault, 7, 3);
        }

        return data;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void MacrosAndSettingsAreTriedAndPutBack()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        var screen = new Person { Does = GameModeKey(keyboard) };
        Assert.True(Run(2, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        AssertNoMarks();

        // The macro, then the profile; four kinds of setting, each put back at once.
        Assert.Equal(2 + 8, screen.Saves);
        Assert.Equal(screen.Saves, screen.Questions.Count(q => q.StartsWith("Type yes and press Enter to save", StringComparison.Ordinal)));
        string result = Result();
        Assert.DoesNotContain("not possible", result);
        Assert.DoesNotContain("FAILED", result);
        string[] shown = [.. result.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()[2..].Split(':')[0])];
        Assert.Equal(
            [
                "macro while the key is held",
                "brightness", "Win lock (Windows key)", "indicator lights (Caps Lock)",
                "switching to Game Mode", "Game Mode light", "Game Mode animation", "Win lock in Game Mode (Windows key)", "FlashTap in Game Mode", "press distance in Game Mode", "leaving Game Mode",
                "polling rate in Game Mode", "leaving the polling rate of Game Mode", "polling rate", "everything put back and compared",
            ],
            shown);
    }

    /// <summary>The session for what session 2 could not try at first. It puts file 72 back as it was, which the app itself would not write.</summary>
    [Fact]
    public void GameModeAloneIsTriedAndPutBack()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        var screen = new Person { Does = GameModeKey(keyboard) };
        Assert.True(Run(4, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        AssertNoMarks();
        Assert.Equal(2, screen.Saves);
        Assert.Contains("press distance in Game Mode: worked", Result());
        Assert.Contains("Game Mode animation: worked", Result());
        Assert.Contains("exactly as stored in the backup", screen.Text);
    }

    [Fact]
    public void EffectsOnChosenKeysAreTriedAndPutBack()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        var screen = new Person();
        Assert.True(Run(5, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        AssertNoMarks();
        Assert.Equal(2, screen.Saves);
        Assert.Contains("typing effect on chosen keys: worked", Result());

        StoredProfile original = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso)[1].Profile!;
        TrySet set = Assert.Single(Sessions.Fifth).Make(original);
        Assert.Equal(["lighting list"], ProfileEditor.Apply(original, set.Document).DifferencesFrom(original));
        Assert.Equal(4, ProfileEditor.Apply(original, set.Document).LayerCount);
    }

    /// <summary>All keys must still type, or nobody could answer.</summary>
    [Fact]
    public void TheControllerIsTurnedOnAndOff()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.RestartsForUsb = true;
        Snapshot before = new(keyboard);
        var during = new List<byte>();
        int waits = 0;
        var screen = new Person
        {
            Does = said =>
            {
                if (said == "watch")
                {
                    during.Add(keyboard.Properties[282][0]);
                }
            },
            Wait = _ => keyboard.IsConnected = ++waits % 4 == 0,
        };
        Assert.True(Run(6, keyboard, screen), screen.Text);
        Assert.Equal([13, 13, 13, 13, 13], during);
        Assert.Equal([0, 0, 0, 0], keyboard.Properties[282]);
        before.AssertSame(keyboard);
        AssertNoMarks();
        Assert.Equal(2, screen.Saves);
        Assert.Contains("a controller in Windows: worked", Result());
        Assert.True(screen.Text.IndexOf("Backup saved", StringComparison.Ordinal) < screen.Text.IndexOf("hold only Esc", StringComparison.Ordinal));
        Assert.True(screen.Text.IndexOf("hold only Esc", StringComparison.Ordinal) < screen.Text.IndexOf("Saving.", StringComparison.Ordinal));
    }

    [Fact]
    public void AControllerThatIsOnAlreadyIsLeftAlone()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.Properties[282] = [9, 0, 0, 0];
        var screen = new Person();
        Assert.True(Run(6, keyboard, screen), screen.Text);
        AssertNothingWritten(keyboard);
        Assert.Contains("not possible", Result());
    }

    /// <summary>The profile first, then the controller on and off, and the profile back.</summary>
    [Fact]
    public void ControllerKeysAreTriedWhileItIsOn()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.RestartsForUsb = true;
        Snapshot before = new(keyboard);
        var during = new List<(byte, int)>();
        int waits = 0;
        var screen = new Person
        {
            Does = said =>
            {
                if (said == "watch")
                {
                    during.Add((keyboard.Properties[282][0], StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso).Sum(entry => (entry.Profile?.Document.Remap ?? []).Count(key => ControllerTargets.IsTarget(key.Value)))));
                }
            },
            Wait = _ => keyboard.IsConnected = ++waits % 4 == 0,
        };
        Assert.True(Run(7, keyboard, screen), screen.Text);
        Assert.Equal([(0, 4), .. Enumerable.Repeat(((byte)13, 4), 6)], during);
        Assert.Equal([0, 0, 0, 0], keyboard.Properties[282]);
        before.AssertSame(keyboard);
        AssertNoMarks();
        Assert.Equal(4, screen.Saves);
        Assert.Contains("a trigger that follows the key: worked", Result());
        Assert.DoesNotContain("not possible", Result());

        StoredProfile original = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso)[1].Profile!;
        TrySet set = Assert.Single(Sessions.Seventh).Make(original);
        string[] keys = [.. set.Document.Remap!.Where(entry => ControllerTargets.IsTarget(entry.Value)).Select(entry => entry.Key)];
        Assert.Equal(4, keys.Length);
        Assert.Empty(keys.Intersect(["Y", "N", "U", "S", "Q", "E"]));
        Assert.Equal([NewKinds.Controller], NewKinds.KindsOf(original.Document, set.Document));
    }

    /// <summary>After closing the window while it is a controller, that is turned off before the profile is put back.</summary>
    [Fact]
    public void TheControllerIsPutBackBeforeTheProfile()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        var first = new Person { Does = said => { if (said == "watch" && keyboard.Properties[282][0] == 13) { throw new WindowClosedException(); } } };
        Assert.Throws<WindowClosedException>(() => Run(7, keyboard, first));
        Assert.Equal(2, Directory.GetFiles(_folder, "*to-put-back.json").Length);
        var second = new Person { IsOnlyPuttingBack = true };
        Assert.True(Run(7, keyboard, second), second.Text);
        Assert.True(second.Text.IndexOf("Your settings are back", StringComparison.Ordinal) < second.Text.IndexOf("Your profile is back", StringComparison.Ordinal), second.Text);
        before.AssertSame(keyboard);
        AssertNoMarks();
    }

    /// <summary>A reset with Esc puts back the factory's settings. The next start must still be able to finish.</summary>
    [Fact]
    public void AfterAResetWithEscTheNextStartFinishes()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        Assert.Throws<WindowClosedException>(() => Run(6, keyboard, new Person { CloseAt = 2 }));
        Assert.True(HasMarks());
        Assert.Equal([13, 0, 0, 0], keyboard.Properties[282]);
        keyboard.Properties[282] = [0, 0, 0, 0];
        keyboard.Properties[2] = [0xe8, 3, 0, 0];
        Assert.True(Run(6, keyboard, new Person { IsOnlyPuttingBack = true }));
        before.AssertSame(keyboard);
        AssertNoMarks();
    }

    [Fact]
    public void TheSetsAreOfTheKindsTheyAreListedUnder()
    {
        SimulatedKeyboard keyboard = Keyboard();
        StoredProfile original = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso)[1].Profile!;
        foreach (PlannedSet planned in (PlannedSet[])[.. Sessions.Second, .. Sessions.First.Skip(2)])
        {
            TrySet set = planned.Make(original);
            Assert.Empty(set.Missing);
            Assert.Equal(planned.Kind == NewKinds.Macros, set.Document.Macros!.Any(entry => entry.Value.IsWhileHeld && !original.Document.Macros!.Names.Contains(entry.Key)));
            string[] changed = [.. set.Document.Macros!.Names.Except(original.Document.Macros!.Names), .. set.Document.MultiAction!.Names.Except(original.Document.MultiAction!.Names)];
            Assert.Equal(set.Steps.Count, changed.Length);
            Assert.Empty(changed.Intersect(["Y", "N", "U", "S", "Q", "E", "Enter", "Esc", "Bksp", "Fn"]));

            // What they send never answers a question by itself.
            Assert.All(changed.Where(key => set.Document.Macros!.TryGet(key, out _)), key =>
            {
                Assert.True(set.Document.Macros!.TryGet(key, out MacroSettings? macro));
                Assert.DoesNotContain(macro!.Text ?? string.Concat(macro.Steps!.Where(step => !step.EndsWith("ms", StringComparison.Ordinal)).Select(step => step[..1])), c => "ynusq".Contains(char.ToLowerInvariant(c)));
            });
        }

        StoredSettings settings = Settings(keyboard);
        foreach (string kind in (string[])[NewKinds.Board, NewKinds.GameMode, NewKinds.GamePollingRate, NewKinds.PollingRate])
        {
            SettingsSet set = SettingsSet.Choices(kind, settings, original.Document)[0];
            Assert.Equal([kind], SettingsPlan.Make(settings, set.Board, set.Game).Kinds);
        }
    }

    /// <summary>Full brightness is a cost of its own, so it never goes there, and comes back to what was read.</summary>
    [Theory]
    [InlineData(1000)]
    [InlineData(300)]
    [InlineData(650)]
    public void BrightnessComesBackToWhatItWas(int stored)
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.Properties[2] = [(byte)stored, (byte)(stored >> 8), 0, 0];
        Snapshot before = new(keyboard);
        var screen = new Person { Does = GameModeKey(keyboard) };
        Assert.True(Run(2, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        Assert.Equal(stored % 100 != 0, Result().Contains("brightness: not possible"));
        Assert.Contains("Win lock (Windows key): worked", Result());
        if (stored < 1000)
        {
            Assert.DoesNotContain(keyboard.Requests, r => r[3] == Command.Set && r[4] == 2 && r[5] == 0 && BitConverter.ToUInt16(r, 6) == 1000);
        }
    }

    [Fact]
    public void ACopyIsCreatedAndDeletedAgain()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Snapshot before = new(keyboard);
        var screen = new Person();
        Assert.True(Run(3, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        AssertNoMarks();
        Assert.Equal(2, screen.Saves);
        Assert.Contains("creating a profile: worked", Result());
        Assert.Contains("deleting a profile: worked", Result());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void OfFiveProfilesTheLastIsDeletedAndCreatedAgain(int active)
    {
        SimulatedKeyboard keyboard = Keyboard(profiles: 5);
        keyboard.SwitchProfile(active);
        Snapshot before = new(keyboard);
        var screen = new Person();
        Assert.True(GuidedRuns.Make(3, keyboard, _folder, screen, isRehearsed: true).Run(), screen.Text);
        before.AssertSame(keyboard, isLastNew: true);
        AssertNoMarks();
        Assert.Equal(2, screen.Saves);
        Assert.False(Directory.Exists(Path.Combine(_folder, "Rehearsal")));

        // What won't be the same is said before the first question about saving.
        string said = screen.Text;
        Assert.InRange(said.IndexOf("numbers of its files", StringComparison.Ordinal), 0, said.IndexOf("Delete Profile 5", StringComparison.Ordinal));

        Clear();
        Snapshot again = new(keyboard);
        Assert.True(Run(3, keyboard, new Person()));
        again.AssertSame(keyboard, isLastNew: true);
    }

    [Fact]
    public void AFifthProfileThatCantBeCreatedAgainIsNotDeleted()
    {
        SimulatedKeyboard keyboard = Keyboard(profiles: 5);
        ushort last = FileReferences.ProfileIds(keyboard.Files[15])[^1];
        keyboard.Files[last] = keyboard.Files[last][..10];
        var screen = new Person();
        Assert.True(Run(3, keyboard, screen));
        Assert.Contains("Nothing was written", screen.Text);
        AssertNothingWritten(keyboard);
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    [InlineData(3, 5)]
    [InlineData(6, 3)]
    [InlineData(7, 3)]
    public void TheyCanBeStoppedOrClosedAtEveryQuestion(int session, int profiles)
    {
        SimulatedKeyboard first = Keyboard(profiles);
        var whole = new Person { Does = GameModeKey(first) };
        Assert.True(Run(session, first, whole));
        for (int at = 1; at <= whole.Count; at++)
        {
            foreach (bool isClosed in (bool[])[false, true])
            {
                Clear();
                SimulatedKeyboard keyboard = Keyboard(profiles);
                Snapshot before = new(keyboard);
                var screen = new Person { StopAt = isClosed ? 0 : at, CloseAt = isClosed ? at : 0, Does = GameModeKey(keyboard) };
                if (isClosed)
                {
                    Assert.Throws<WindowClosedException>(() => Run(session, keyboard, screen));
                }
                else
                {
                    bool isPutBack = Run(session, keyboard, screen);
                    Assert.Equal(!HasMarks(), isPutBack);
                }

                if (HasMarks())
                {
                    // Whichever session is started next puts it back first.
                    var second = new Person { IsOnlyPuttingBack = true, Does = GameModeKey(keyboard) };
                    Assert.True(Run((at % 3) + 1, keyboard, second), $"{at}: {second.Text}");
                }

                before.AssertSame(keyboard, isLastNew: profiles == 5);
                AssertNoMarks();
            }
        }
    }

    [Theory]
    [MemberData(nameof(Faults))]
    public void AFailureInAnySaveCanBePutBack(string kind, int session, int profiles)
    {
        SimulatedFault fault = Enum.Parse<SimulatedFault>(kind);
        int saves = session switch { 2 => 11, 7 => 4, _ => 2 }, failed = 0;
        for (int save = 1; save <= saves; save++)
        {
            foreach (byte command in (byte[])[Command.Create, Command.BeginWrite, Command.Delete, Command.Set])
            {
                if (session == 2 && save > 3 && command is (Command.Create or Command.Delete))
                {
                    continue; // settings never do that
                }

                bool isDone = false;
                for (int nth = 1; nth <= 3 && (nth == 1 || isDone); nth++)
                {
                    Clear();
                    SimulatedKeyboard keyboard = Keyboard(profiles);
                    Snapshot before = new(keyboard);
                    int seen = 0;
                    isDone = false;
                    var screen = new Person { Does = GameModeKey(keyboard) };
                    keyboard.Fault = (_, request) =>
                    {
                        if (isDone || screen.Saves != save || request[3] != command || ++seen != nth)
                        {
                            return SimulatedFault.None;
                        }

                        isDone = true;
                        return fault;
                    };

                    string where = $"{kind}, save {save}, command {command}, number {nth}";
                    Assert.True(Run(session, keyboard, screen) == !HasMarks(), where);
                    if (HasMarks())
                    {
                        failed++;
                        Assert.Contains("NOT put back", screen.Text);
                        keyboard.Fault = null;
                        keyboard.IsConnected = false; // unplugged, and plugged in again
                        keyboard.IsConnected = true;
                        var second = new Person { IsOnlyPuttingBack = true, Does = GameModeKey(keyboard) };
                        Assert.True(Run(session, keyboard, second), $"{where}\n{screen.Text}\n-----\n{second.Text}");
                    }

                    before.AssertSame(keyboard, isLastNew: profiles == 5, where);
                    AssertNoMarks();
                }
            }
        }

        // When it becomes a controller it restarts, which looks the same as a lost answer. So that is no failure, and the session goes on.
        bool looksLikeARestart = session == 6 && fault is SimulatedFault.ReplyLost or SimulatedFault.UnpluggedAfter;
        Assert.Equal(!looksLikeARestart, failed > 0);
    }

    /// <summary>With a new polling rate it may restart instead of answering, and be away for a few seconds.</summary>
    [Fact]
    public void ARestartForAPollingRateIsWaitedFor()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.RestartsForUsb = true;
        Snapshot before = new(keyboard);
        int waits = 0;
        var screen = new Person
        {
            Does = GameModeKey(keyboard),
            Wait = _ => keyboard.IsConnected = ++waits % 4 == 0,
        };
        Assert.True(Run(2, keyboard, screen), screen.Text);
        before.AssertSame(keyboard);
        Assert.Contains("polling rate: worked", Result());
        Assert.True(waits > 4);
    }

    [Fact]
    public void AKeyboardThatStaysAwayIsPutBackAtTheNextStart()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.RestartsForUsb = true;
        Snapshot before = new(keyboard);
        var screen = new Person { Does = GameModeKey(keyboard), Wait = _ => keyboard.IsConnected = false };
        Assert.False(Run(2, keyboard, screen));
        Assert.Contains("Unplug the keyboard", screen.Text);
        keyboard.IsConnected = true;
        Assert.True(Run(1, keyboard, new Person { IsOnlyPuttingBack = true }));
        before.AssertSame(keyboard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(7)]
    public void NothingIsSavedWithoutTheWord(int session)
    {
        SimulatedKeyboard keyboard = Keyboard();
        var screen = new Person { SaysYes = _ => false };
        Assert.True(Run(session, keyboard, screen));
        AssertNothingWritten(keyboard);
        AssertNoMarks();
        Assert.Contains("skipped", screen.Text);
    }

    /// <summary>Everything in these sessions is allowed on a real keyboard, so none of it is left out.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void ARealKeyboardIsOpenedForEverySession(int session)
    {
        var real = new RealKeyboard();
        Assert.Throws<InvalidOperationException>(() => GuidedRuns.Make(session, real, _folder, new Person()).Run());
        Assert.Equal(1, real.TimesOpened);
        AssertNoMarks();
    }

    [Fact]
    public void OtherChangesInTheListAreLeftAlone()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Assert.Throws<WindowClosedException>(() => Run(3, keyboard, new Person { CloseAt = 2 }));
        Assert.True(HasMarks());
        ushort copy = FileReferences.ProfileIds(keyboard.Files[15])[^1];
        keyboard.Files[copy][32] ^= 1; // renamed by something else, so it isn't the test's own copy any more
        int requests = keyboard.Requests.Count;
        var screen = new Person { IsOnlyPuttingBack = true };
        Assert.False(Run(3, keyboard, screen));
        Assert.Contains("aren't what this test left there", screen.Text);
        Assert.Equal(0, screen.Saves);
        Assert.DoesNotContain(keyboard.Requests.Skip(requests), IsWrite);
    }

    private static SimulatedKeyboard Keyboard(int profiles = 3)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[72] = [0x63, 0, 1, 20, 1, 19, 0, 30, 0, 29, 1, 10, 3, 3]; // like a new keyboard: Rapid Trigger starts at 1 mm, not at the press distance
        StoredProfile first = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso)[0].Profile!;
        for (int count = 3; count < profiles; count++)
        {
            string folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;
            var saver = new ProfileListSaver(keyboard, folder, new UnfinishedSaves(folder), () => []) { Wait = _ => { } };
            Assert.True(saver.Save(new ListApproval(ProfileListChange.Create(keyboard.Files[15], first))).IsDone);
            Directory.Delete(folder, recursive: true);
        }

        keyboard.Requests.Clear();
        return keyboard;
    }

    private static StoredSettings Settings(SimulatedKeyboard keyboard) => StoredSettings.Read(keyboard.Properties, keyboard.Files, keyboard.Model);

    /// <summary>Fn+G, when the guide asks for it.</summary>
    private static Action<string> GameModeKey(SimulatedKeyboard keyboard) => said =>
    {
        if (said.Contains("Press Fn+G"))
        {
            keyboard.Properties[225] = [(byte)(said.Contains("to turn Game Mode on") ? 1 : 0), 0, 0, 0];
        }
    };

    private static bool IsWrite(byte[] request) => request[3] is Command.BeginWrite or Command.WriteMore or Command.Create or Command.Delete or Command.Set;

    private static void AssertNothingWritten(SimulatedKeyboard keyboard) => Assert.DoesNotContain(keyboard.Requests, IsWrite);

    private bool Run(int session, SimulatedKeyboard keyboard, Person person) => GuidedRuns.Make(session, keyboard, _folder, person).Run();

    private bool HasMarks() => Directory.GetFiles(_folder, "*to-put-back.json").Length > 0;

    private void AssertNoMarks() => Assert.False(HasMarks());

    private string Result() => File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "result-*.txt")));

    private void Clear()
    {
        Directory.Delete(_folder, recursive: true);
        Directory.CreateDirectory(_folder);
    }

    /// <summary>Everything a session must leave as it was.</summary>
    private sealed class Snapshot(SimulatedKeyboard keyboard)
    {
        private readonly StoredSettings _settings = Settings(keyboard);
        private readonly IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> _profiles = StoredProfile.ReadAll(Copy(keyboard), KeyboardModel.Clipper.Iso);
        private readonly IReadOnlyList<ushort> _ids = FileReferences.ProfileIds([.. keyboard.Files[15]]);

        public void AssertSame(SimulatedKeyboard after, bool isLastNew = false, string where = "")
        {
            Assert.True(Settings(after).HasSameContents(_settings), where);
            Assert.Equal([1, 0, 0, 0], after.Properties[3]);
            Assert.Equal((0, 0), (after.ReturnsWithMissingFiles, after.LoadsOfTooManyLayers));
            IReadOnlyList<ushort> ids = FileReferences.ProfileIds(after.Files[15]);
            Assert.Equal(_ids.SkipLast(isLastNew ? 1 : 0), ids.SkipLast(isLastNew ? 1 : 0));
            var now = StoredProfile.ReadAll(after.Files, KeyboardModel.Clipper.Iso);
            Assert.Equal(_profiles.Count, now.Count);
            foreach ((var was, var isNow) in _profiles.Zip(now))
            {
                Assert.Equal(was.Profile?.Name, isNow.Profile?.Name);
                Assert.True(was.Profile is null ? isNow.Profile is null : Guide.IsSame(was.Profile, isNow.Profile!), where);
            }
        }

        private static Dictionary<ushort, byte[]> Copy(SimulatedKeyboard keyboard) => keyboard.Files.ToDictionary(file => file.Key, file => (byte[])[.. file.Value]);
    }

    private sealed class RealKeyboard : KeyboardConnector
    {
        public override event EventHandler? DevicesChanged
        {
            add { }
            remove { }
        }

        public int TimesOpened { get; private set; }

        public override bool IsPresent() => true;

        internal override IHidTransport Open()
        {
            TimesOpened++;
            throw new InvalidOperationException();
        }
    }
}
