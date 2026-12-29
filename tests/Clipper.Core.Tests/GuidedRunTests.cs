using Clipper.Core.Simulation;
using Clipper.Formats;
using Clipper.GuidedTest;

namespace Clipper.Core.Tests;

public sealed class GuidedRunTests : IDisposable
{
    private const int Position = 3;
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    private string Mark => Path.Combine(_folder, "to-put-back.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void AWholeRunTriesEveryKindAndPutsTheProfileBack()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        int position = Suitable(keyboard);
        StoredProfile[] before = Profiles(keyboard);
        var screen = new Person();
        Assert.True(Run(keyboard, screen), screen.Text);

        AssertPutBack(keyboard, before);
        Assert.False(File.Exists(Mark));
        Assert.Equal(3, screen.Questions.Count(q => q.StartsWith("Type yes and press Enter to save", StringComparison.Ordinal)));
        Assert.Equal(10, screen.Choices);
        string result = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "result-*.txt")));
        Assert.DoesNotContain("not possible", result);
        Assert.DoesNotContain("FAILED", result);
        Assert.DoesNotContain(before[position].Name, result);
        Assert.Contains("put back and compared: yes", result);
    }

    /// <summary>What it asks about is exactly what the app calls untried, and nothing that a real keyboard still refuses.</summary>
    [Fact]
    public void TheStepsMatchTheKindsThatAreSaved()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile original = Profiles(keyboard)[Suitable(keyboard)];
        var all = new List<string>();
        foreach (Func<StoredProfile, TrySet> make in TrySet.Session1)
        {
            TrySet set = make(original);
            StoredProfile wanted = ProfileEditor.Apply(original, set.Document);
            Assert.Equal(set.Steps.Select(step => step.Kind).Distinct().Order(), UntriedChanges.Find(original, wanted).Order());
            Assert.Null(NewKinds.ProblemOf(original.Document, wanted.Document));
            all.AddRange(set.Steps.Select(step => step.Kind));

            string[] own = ["Y", "N", "U", "S", "Q", "E", "Enter", "Esc", "Bksp", "Fn"]; // these answer, so they stay as they are
            string[] changed = [.. set.Document.Remap!.Names.Except(original.Document.Remap!.Names), .. set.Document.TapHold!.Names.Except(original.Document.TapHold!.Names),
                .. set.Document.TapLock!.Except(original.Document.TapLock!), .. set.Document.RapidTrigger!.Names.Except(original.Document.RapidTrigger!.Names)];
            Assert.NotEmpty(changed);
            Assert.Empty(changed.Intersect(own));
        }

        Assert.Equal(
            ["Fn keys", "FlashTap", "Rapid Trigger", "Tap Lock", "indicator colours", "key combinations", "keys that do nothing", "mouse or media keys", "renaming", "tap and hold"],
            all.Distinct().Order(StringComparer.Ordinal).OrderBy(kind => kind == "Fn keys" ? 0 : 1));
    }

    [Fact]
    public void ItCanBeStoppedAtEveryQuestion()
    {
        var whole = new Person();
        Assert.True(Run(SimulatedKeyboard.WithSampleProfiles(), whole));
        for (int stop = 1; stop <= whole.Count; stop++)
        {
            Clear();
            SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
            StoredProfile[] before = Profiles(keyboard);
            var screen = new Person { StopAt = stop };
            bool isPutBack = Run(keyboard, screen);
            Assert.Equal(!File.Exists(Mark), isPutBack);
            if (isPutBack)
            {
                AssertPutBack(keyboard, before);
            }
            else
            {
                Assert.Contains("NOT put back", screen.Text); // stopped at the question about just that
                Assert.True(Run(keyboard, new Person { IsOnlyPuttingBack = true }));
                AssertPutBack(keyboard, before);
            }
        }
    }

    [Fact]
    public void NothingIsSavedWithoutTheWord()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        var screen = new Person { SaysYes = _ => false };
        Assert.True(Run(keyboard, screen));
        Assert.DoesNotContain(keyboard.Requests, r => r[3] is Command.BeginWrite or Command.Create or Command.Delete or Command.Set);
        Assert.Contains("skipped", screen.Text);
    }

    [Fact]
    public void AnAnswerThatItDidNotWorkStillPutsTheProfileBack()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile[] before = Profiles(keyboard);
        var screen = new Person { Answer = 'n' };
        Assert.True(Run(keyboard, screen));
        AssertPutBack(keyboard, before);
        Assert.Contains("DIDN'T WORK", screen.Text);
    }

    /// <summary>Each of the three saves goes wrong at different moments. The next start puts the profile back first.</summary>
    [Theory]
    [InlineData(nameof(SimulatedFault.Refused))]
    [InlineData(nameof(SimulatedFault.Unanswered))]
    [InlineData(nameof(SimulatedFault.ReplyLost))]
    [InlineData(nameof(SimulatedFault.UnpluggedBefore))]
    [InlineData(nameof(SimulatedFault.UnpluggedAfter))]
    [InlineData(nameof(SimulatedFault.Freezes))]
    public void AFailureInAnySaveCanBePutBack(string kind)
    {
        SimulatedFault fault = Enum.Parse<SimulatedFault>(kind);
        int notPutBack = 0;
        for (int save = 1; save <= 3; save++)
        {
            foreach (byte command in (byte[])[Command.Open, Command.Create, Command.BeginWrite, Command.WriteMore, Command.Delete, Command.Set])
            {
                for (int nth = 1; nth <= 2; nth++)
                {
                    Clear();
                    SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
                    StoredProfile[] before = Profiles(keyboard);
                    int seen = 0;
                    var screen = new Person();
                    bool isDone = false;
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
                    bool isPutBack = Run(keyboard, screen);
                    Assert.Equal(!File.Exists(Mark), isPutBack);
                    if (!isPutBack)
                    {
                        notPutBack++;
                        Assert.Contains("NOT put back", screen.Text);
                        keyboard = Replug(keyboard);
                        var second = new Person { IsOnlyPuttingBack = true };
                        Assert.True(Run(keyboard, second), $"{where}: {second.Text}");
                        Assert.Contains("ended before your profile was put back", second.Text);
                    }

                    AssertPutBack(keyboard, before);
                    Assert.False(File.Exists(Mark));
                }
            }
        }

        Assert.True(notPutBack > 0);
    }

    /// <summary>After it freezes, the program must not send anything more.</summary>
    [Fact]
    public void AFrozenKeyboardGetsNothingMore()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        int sent = 0;
        bool isFrozen = false;
        keyboard.Fault = (_, request) =>
        {
            sent += isFrozen ? 1 : 0;
            isFrozen |= request[3] == Command.BeginWrite;
            return isFrozen ? SimulatedFault.Freezes : SimulatedFault.None;
        };
        var screen = new Person();
        Assert.False(Run(keyboard, screen));
        Assert.Equal((true, 0), (isFrozen, sent));
        Assert.Contains("Unplug the keyboard", screen.Text);
    }

    [Fact]
    public void AClosedWindowIsPutBackAtTheNextStart()
    {
        for (int at = 1; at <= 14; at++)
        {
            Clear();
            SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
            StoredProfile[] before = Profiles(keyboard);
            var screen = new Person { CloseAt = at };
            Assert.Throws<WindowClosedException>(() => Run(keyboard, screen));
            if (File.Exists(Mark))
            {
                Assert.True(Run(keyboard, new Person { IsOnlyPuttingBack = true }));
            }

            AssertPutBack(keyboard, before);
        }
    }

    [Fact]
    public void ItRefusesWhatItWasNotMadeFor()
    {
        Assert.True(Run(SimulatedKeyboard.WithSampleProfiles(), new Person()));
        SimulatedKeyboard sixLayers = SimulatedKeyboard.WithSampleProfiles();
        sixLayers.UseSixLayers();
        AssertRefused(sixLayers, "more than 5 lighting layers");

        SimulatedKeyboard firmware = SimulatedKeyboard.WithSampleProfiles();
        firmware.Properties[0x13] = [2, 0, 71, 0];
        AssertRefused(firmware, "firmware 2.0.71");

        SimulatedKeyboard mode = SimulatedKeyboard.WithSampleProfiles();
        mode.Properties[3] = [2, 0, 0, 0];
        AssertRefused(mode, "Nothing was written");

        void AssertRefused(SimulatedKeyboard keyboard, string reason)
        {
            Clear();
            var screen = new Person();
            Run(keyboard, screen);
            Assert.Contains(reason, screen.Text);
            Assert.False(File.Exists(Mark));
            Assert.Equal(0, screen.Saves);
        }
    }

    [Fact]
    public void ItWaitsForOtherProgramsBeforeOpeningTheKeyboard()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        int asked = 0;
        var screen = new Person();
        IReadOnlyList<string> Others()
        {
            Assert.True(asked > 0 || keyboard.Requests.Count == 0);
            return ++asked <= 2 ? ["Clipper Companion"] : [];
        }

        Assert.True(Run(keyboard, screen, Others));
        Assert.Equal(3, screen.Saves);
        Assert.Contains("Please close: Clipper Companion", screen.Text);
    }

    [Fact]
    public void ARepairIsOnlyMadeWithItsOwnWord()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        const ushort Games = 28200;
        keyboard.Files[Games].AsSpan(16, 2).Clear(); // the third profile can be read, but not its distances
        keyboard.Files[28210] = [0x69, 0x6c, 1, 0, .. keyboard.Files[28210][4..8]];
        BitConverter.GetBytes((ushort)28211).CopyTo(keyboard.Files[Games], 24);
        Assert.Contains(Profiles(keyboard), profile => profile.HasStandInDistances);
        var no = new Person();
        Assert.True(Run(keyboard, no));
        Assert.Contains(Profiles(keyboard), profile => profile.HasStandInDistances);
        Assert.Contains("repairing press distances: skipped", no.Text);

        Clear();
        var yes = new Person { Repairs = true };
        Assert.True(Run(keyboard, yes));
        Assert.Contains("repairing press distances: worked", yes.Text);
    }

    private static StoredProfile[] Profiles(SimulatedKeyboard keyboard) => [.. StoredProfile.ReadAll(keyboard.Files, isIso: true).Select(entry => entry.Profile).OfType<StoredProfile>()];

    private static int Suitable(SimulatedKeyboard keyboard)
    {
        StoredProfile[] profiles = Profiles(keyboard);
        int[] suitable = [.. Enumerable.Range(0, profiles.Length).Where(i => !profiles[i].HasStandInDistances && profiles[i].Document.CanChangeActions)];
        return suitable.Contains(Position) ? Position : suitable[^1];
    }

    private static SimulatedKeyboard Replug(SimulatedKeyboard old)
    {
        var keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files.Clear();
        foreach ((ushort id, byte[] contents) in old.Files)
        {
            keyboard.Files[id] = contents;
        }

        keyboard.Properties[KeyboardSettings.ActiveProfileProperty] = old.Properties[KeyboardSettings.ActiveProfileProperty];
        return keyboard;
    }

    private static void AssertPutBack(SimulatedKeyboard keyboard, StoredProfile[] before)
    {
        StoredProfile[] after = Profiles(keyboard);
        Assert.Equal(before.Length, after.Length);
        Assert.All(before.Zip(after), pair => Assert.Empty(pair.Second.DifferencesFrom(pair.First)));
        Assert.Equal(before.Select(profile => profile.Name), after.Select(profile => profile.Name));
        Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);
        Assert.Equal((0, 0), (keyboard.ReturnsWithMissingFiles, keyboard.LoadsOfTooManyLayers));
    }

    private void Clear()
    {
        Directory.Delete(_folder, recursive: true);
        Directory.CreateDirectory(_folder);
    }

    private bool Run(SimulatedKeyboard keyboard, Person person, Func<IReadOnlyList<string>>? others = null)
    {
        var saver = new ProfileSaver(keyboard, Path.Combine(_folder, "Saves"), Path.Combine(_folder, "Unfinished"), () => []) { Wait = _ => { }, SendTimeout = TimeSpan.FromMilliseconds(200) };
        return new GuidedRun(keyboard, saver, _folder, person, others ?? (() => []), keyboard.SwitchProfile).Run();
    }

    private sealed class WindowClosedException : Exception;

    /// <summary>Answers like a person who says yes to everything, unless told otherwise.</summary>
    private sealed class Person : IGuideScreen
    {
        private readonly List<string> _said = [];

        public int StopAt { get; init; }

        public int CloseAt { get; init; }

        public char Answer { get; init; } = 'y';

        public bool Repairs { get; init; }

        public bool IsOnlyPuttingBack { get; init; }

        public Func<string, bool> SaysYes { get; init; } = _ => true;

        public List<string> Questions { get; } = [];

        public int Count { get; private set; }

        public int Choices { get; private set; }

        public int Saves { get; private set; }

        public string Text => string.Join("\n", _said);

        public void Say(string line)
        {
            _said.Add(line);
            Saves += line.StartsWith("Saving.", StringComparison.Ordinal) ? 1 : 0;
        }

        public string Ask(string question)
        {
            Next(question);
            return question.StartsWith("Type repair", StringComparison.Ordinal) ? Repairs ? "repair" : ""
                : question.Contains("from the beginning") ? IsOnlyPuttingBack ? "" : "yes"
                : question.StartsWith("Type yes", StringComparison.Ordinal) && SaysYes(question) ? "yes" : "";
        }

        public char Choose(string question, string letters)
        {
            Choices++;
            Next(question);
            Assert.Contains(Answer, letters);
            return Answer;
        }

        public void Watch(int? virtualKey, string? name) => Next("watch");

        private void Next(string question)
        {
            Questions.Add(question);
            Count++;
            if (Count == StopAt)
            {
                throw new StopRequestedException();
            }

            if (Count == CloseAt)
            {
                throw new WindowClosedException();
            }
        }
    }
}
