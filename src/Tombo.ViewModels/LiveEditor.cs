using CommunityToolkit.Mvvm.ComponentModel;
using Tombo.Core;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <param name="First">How far the key is pressed, in millimetres.</param>
/// <param name="Second">The other key of a FlashTap pair, or 0.</param>
/// <param name="Sent">For each of <see cref="LiveEditor.Lanes"/>, whether that key is sent.</param>
public sealed record LiveSample(double First, double Second, IReadOnlyList<bool> Sent);

/// <summary>
/// Shows what settings do with a moving key, before anything is saved: what the profile has now next to what is being tried. The movement comes from
/// a slider, an example, or the keyboard itself while it is a controller.
/// </summary>
public sealed partial class LiveEditor : EditorViewModel
{
    public const int SamplesShown = 180;
    private const string BySlider = "The slider", ByKeyboard = "The keyboard", NoFlashTap = "Each key for itself";

    private static readonly (string Code, string Name)[] Modes = [("last", "The last key wins"), ("first", "The first key wins"), ("neutral", "Neither is sent")];

    /// <summary>How far a key is pressed after this many seconds. The second key of a pair does the same half a turn later.</summary>
    private static readonly (string Name, double Turn, Func<double, double> Depth)[] Examples =
    [
        ("Quick taps", 0.5, turn => 1.9 * (1 - Math.Cos(2 * Math.PI * turn))),
        ("A slow press", 4, turn => 1.9 * (1 - Math.Cos(2 * Math.PI * turn))),
        ("Small moves while it is down", 4, turn => turn is < 0.1 or > 0.9 ? 26 * Math.Min(turn, 1 - turn) : 2.6 + (0.7 * Math.Sin(2 * Math.PI * 5 * (turn - 0.1)))),
    ];

    private readonly ProfileViewModel _owner;
    private readonly List<LiveSample> _samples = [];
    private (ProfileEdits? Edits, byte? Key) _shown;
    private Trial _now = new(new KeyPressSettings(2), false, null), _trying = new(new KeyPressSettings(2), false, null);
    private KeyPressSettings _settings = new(2);
    private RapidTriggerSettings _rapid = new(0.3, 0.3, false); // remembered while it is off
    private string? _mode;
    private string _source = BySlider;
    private double _depth, _secondDepth;
    private TimeSpan _time;
    private ControllerMode? _controller;

    public LiveEditor(ProfileViewModel owner)
        : base(owner)
    {
        _owner = owner;
        Source = new Choice(name =>
        {
            (_source, _time) = (name, TimeSpan.Zero);
            Clear();
            owner.RefreshSoon();
        });
        PairMode = new Choice(name =>
        {
            _mode = Modes.FirstOrDefault(mode => mode.Name == name).Code;
            UseTrial();
        });
    }

    /// <summary>Raised when there is a new sample, or none any more.</summary>
    public event EventHandler? Moved;

    /// <summary>Null when this app can't read controllers here.</summary>
    public IControllerReader? Reader { get; set; }

    /// <summary>What moves the key.</summary>
    public Choice Source { get; }

    public Choice PairMode { get; }

    /// <summary>The last seconds, oldest first.</summary>
    public IReadOnlyList<LiveSample> Samples => _samples;

    /// <summary>The names of what is compared: the profile as it is, and what is being tried.</summary>
    public IReadOnlyList<string> Lanes => !CanTry ? [] : HasPair
        ? [$"Now: {Name}", $"Now: {SecondName}", $"Trying: {Name}", $"Trying: {SecondName}"]
        : ["Now", "Trying"];

    /// <summary>How often each of <see cref="Lanes"/> was pressed.</summary>
    public IReadOnlyList<int> Presses => HasPair ? [.. _now.Presses, .. _trying.Presses] : [_now.Presses[0], _trying.Presses[0]];

    public bool CanTry => Key is not null && Edits?.Document is { Press: not null, RapidTrigger: not null };

    public string Help => Edits is null ? "This profile can only be looked at."
        : Selected.Count == 0 ? "Select a key to try other settings on it. Nothing is changed until you choose to use them."
        : Measured.Length == 0 ? "This key only switches, so it has no press distance."
        : !CanTry ? "This profile's press distances can't be read."
        : $"Starts from what {Name} has now. Nothing is changed until you choose to use it.";

    /// <summary>Whether the key is one of the two that FlashTap is for.</summary>
    public bool HasPair => Partner is not null;

    public string DepthLabel => $"{Name} (mm)";

    public string SecondLabel => $"{SecondName} (mm)";

    public double Press
    {
        get => CanTry ? _settings.Press : double.NaN;
        set => Try(value, Press, () => _settings = _settings with { Press = Rounded(value, ProfileEdits.ShortestPress) });
    }

    public bool? HasRapidTrigger => CanTry && _settings.RapidTrigger is not null;

    public bool IsRapidTriggerOn => CanTry && _settings.RapidTrigger is not null;

    public double RapidPress
    {
        get => IsRapidTriggerOn ? _rapid.Press : double.NaN;
        set => Try(value, RapidPress, () => UseRapid(_rapid with { Press = Rounded(value, 0.1) }));
    }

    public double RapidRelease
    {
        get => IsRapidTriggerOn ? _rapid.Release : double.NaN;
        set => Try(value, RapidRelease, () => UseRapid(_rapid with { Release = Rounded(value, 0.1) }));
    }

    public bool? IsContinuous => IsRapidTriggerOn && _rapid.IsContinuous;

    public bool IsBySlider => CanTry && _source == BySlider;

    /// <summary>Moved by the person. In millimetres.</summary>
    public double Depth
    {
        get => _depth;
        set => Move(value, _secondDepth);
    }

    public double SecondDepth
    {
        get => _secondDepth;
        set => Move(_depth, value);
    }

    /// <summary>In words, what the picture shows at the moment.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>About reading the keyboard itself, or an empty text.</summary>
    public string SourceText => _source != ByKeyboard || !CanTry ? ""
        : Edits?.Model.HasController != true ? "This app doesn't know a way to read how far this keyboard's keys are pressed."
        : WatchedAt(Key!.Value) is null ? "The keyboard only tells how far a key is pressed while it is a game controller. Make a copy of this profile, select up to six keys there, choose “Prepare these keys” and save."
            + (NewKinds.Refused.Contains(NewKinds.Controller) ? " A real keyboard can't get this yet: nobody has tried it on one." : "")
        : _controller is not { Type: ControllerMode.Xbox } ? "These keys are ready. Turn the Xbox controller on under “Keyboard and Game Mode settings”, and use this profile."
        : Reader?.Read() is null ? "Windows shows no controller from the keyboard."
        : "This comes from the keyboard. Near the top it is less exact: one step is up to about 0.3 mm there.";

    public bool CanPrepare => _source == ByKeyboard && CanTry && Edits?.Model.HasController == true && WatchedAt(Key!.Value) is null;

    public bool CanUse => CanTry && (_settings.Press != PressOf(Key!.Value)?.Press || _settings.RapidTrigger != PressOf(Key!.Value)?.RapidTrigger || _mode != ModeNow
        || Measured.Any(key => PressOf(key) is var other && (other?.Press != _settings.Press || other.RapidTrigger != _settings.RapidTrigger)));

    public string UseText => Measured.Length > 1 ? $"Use for the {Measured.Length} selected keys" : $"Use for {Name}";

    private byte[] Measured => Edits is null ? [] : [.. Selected.Where(key => !Edits.Model.KeysWithoutDistance.Contains(key))];

    private byte? Key => Measured is [var first, ..] ? first : null;

    private string Name => Key is { } key ? Keys.Label(key) : "";

    private FlashTapSettings? Tap => Edits?.Document.FlashTap is { } tap && Key is { } key && (CodeOf(tap.FirstKey) == key || CodeOf(tap.SecondKey) == key) ? tap : null;

    private byte? Partner => Tap is not { } tap ? null : CodeOf(tap.FirstKey) == Key ? CodeOf(tap.SecondKey) : CodeOf(tap.FirstKey);

    private string SecondName => Partner is { } key ? Keys.Label(key) : "";

    private string? ModeNow => Tap is { IsOn: true } tap ? tap.Mode : null;

    public void ToggleRapidTrigger()
    {
        _settings = _settings with { RapidTrigger = IsRapidTriggerOn ? null : _rapid };
        UseTrial();
    }

    public void ToggleContinuous()
    {
        UseRapid(_rapid with { IsContinuous = !_rapid.IsContinuous });
        UseTrial();
    }

    /// <summary>Back to what the key has.</summary>
    public void StartAgain()
    {
        TakeFromKey();
        UseTrial();
    }

    /// <summary>Puts what is being tried into the profile. It is saved like every other change.</summary>
    public void Use()
    {
        if (CanUse)
        {
            byte[] keys = Measured;
            FlashTapSettings? tap = Tap is { } now && _mode != ModeNow ? now with { IsOn = _mode is not null, Mode = _mode ?? now.Mode } : null;
            Change(edits => edits.SetKeyPress(keys, _settings.Press, _settings.RapidTrigger, tap));
        }
    }

    public void Prepare()
    {
        byte[] keys = [.. Measured];
        Change(edits => edits.Watch(keys));
    }

    /// <param name="mode">What the keyboard is now, or null when that isn't known.</param>
    public void ShowMode(ControllerMode? mode)
    {
        if (mode != _controller)
        {
            _controller = mode;
            OnPropertyChanged(nameof(SourceText));
        }
    }

    /// <summary>Called many times a second while this is on show.</summary>
    public void Tick(TimeSpan passed)
    {
        if (!CanTry)
        {
            return;
        }

        _time += passed;
        if (_source == ByKeyboard)
        {
            IReadOnlyList<double>? sent = _controller is { Type: ControllerMode.Xbox } ? Reader?.Read() : null;
            Move(DepthOf(Key, sent), DepthOf(Partner, sent));
        }
        else if (Examples.FirstOrDefault(example => example.Name == _source) is { Name: not null } example)
        {
            // In small steps, as the keyboard does. It looks at a key far more often than this is drawn.
            const int Steps = 16;
            for (int i = Steps - 1; i >= 0; i--)
            {
                double turn = (_time - (passed * i / Steps)).TotalSeconds / example.Turn;
                Move(example.Depth(Math.Max(0, turn) % 1), HasPair && turn > 0.5 ? example.Depth((turn + 0.5) % 1) : 0);
            }
        }

        _samples.Add(new LiveSample(_depth, _secondDepth, HasPair ? [.. _now.Sent, .. _trying.Sent] : [_now.Sent[0], _trying.Sent[0]]));
        if (_samples.Count > SamplesShown)
        {
            _samples.RemoveRange(0, _samples.Count - SamplesShown);
        }

        Status = Words();
        Moved?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRefresh()
    {
        if (_shown != (Edits, Key))
        {
            _shown = (Edits, Key);
            TakeFromKey();
            (_depth, _secondDepth) = (0, 0);
        }

        if (CanTry)
        {
            (Trial now, Trial trying) = (new Trial(PressOf(Key!.Value)!, HasPair, ModeNow, Partner is { } partner ? PressOf(partner) : null), new Trial(_settings, HasPair, _mode));
            if (!now.IsLike(_now) || !trying.IsLike(_trying))
            {
                (_now, _trying) = (now, trying);
                Clear();
            }
        }

        Source.Show([BySlider, .. Examples.Select(example => example.Name), ByKeyboard], _source);
        PairMode.Show([NoFlashTap, .. Modes.Select(mode => mode.Name)], !HasPair ? null : Modes.FirstOrDefault(mode => mode.Code == _mode).Name ?? NoFlashTap);
        Status = Words();
    }

    private byte? CodeOf(string key) => Edits?.Original.Layout.CodeOf(key);

    private static double Rounded(double value, double least) => Math.Round(Math.Clamp(value, least, 3.8), 1);

    /// <summary>What the profile has for this key now.</summary>
    private KeyPressSettings? PressOf(byte key)
    {
        string name = Keys.Label(key);
        return Edits?.Document is { Press: { } press, RapidTrigger: { } rapid } document && press.Of(name) is { } distance
            ? new KeyPressSettings(distance, rapid.TryGet(name, out RapidTriggerSettings? settings) ? settings : null, document.MultiAction?.TryGet(name, out MultiActionSettings? several) == true ? several!.DeepAt : null)
            : null;
    }

    private void TakeFromKey()
    {
        _settings = Key is { } key && PressOf(key) is { } now ? now : new KeyPressSettings(2);
        _rapid = _settings.RapidTrigger ?? _rapid;
        _mode = ModeNow;
    }

    private void UseRapid(RapidTriggerSettings rapid)
    {
        _rapid = rapid;
        _settings = _settings with { RapidTrigger = IsRapidTriggerOn ? rapid : null };
    }

    private void Try(double value, double shown, Action change)
    {
        if (IsRefreshing || !CanTry || value.Equals(shown))
        {
            return;
        }

        if (!double.IsNaN(value))
        {
            change();
        }

        UseTrial();
    }

    private void UseTrial()
    {
        if (!IsRefreshing)
        {
            _owner.RefreshSoon();
        }
    }

    private void Move(double first, double second)
    {
        if (IsRefreshing || !CanTry || double.IsNaN(first) || double.IsNaN(second))
        {
            return;
        }

        bool isOther = first != _depth || second != _secondDepth;
        (_depth, _secondDepth) = (Math.Clamp(first, 0, KeyPressModel.Travel), Math.Clamp(second, 0, KeyPressModel.Travel));
        _now.Move(_depth, _secondDepth);
        _trying.Move(_depth, _secondDepth);
        if (isOther && _source == BySlider)
        {
            Status = Words();
        }
    }

    private void Clear()
    {
        _samples.Clear();
        _now.Clear();
        _trying.Clear();
        Moved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Where this key is among the six that the stored profile makes readable, or null.</summary>
    private int? WatchedAt(byte key) => Edits?.Original.Document is { Remap: { } remap, Press: { } press, RapidTrigger: { } rapid } && Keys.Label(key) is var name
        && remap.TryGet(name, out string? sends) && press.Of(name) == ProfileEdits.ShortestPress && !rapid.TryGet(name, out _)
        && ControllerTargets.Independent.ToList().IndexOf(sends!) is >= 0 and var index ? index : null;

    private double DepthOf(byte? key, IReadOnlyList<double>? sent) =>
        key is { } code && sent is not null && WatchedAt(code) is { } index ? KeyTravel.FromController(sent[index], ProfileEdits.ShortestPress) : 0;

    private string Words()
    {
        if (!CanTry)
        {
            return "";
        }

        KeyPressModel key = _trying.First;
        string next = key.IsDown ? $"Pressed{(key.IsDeep ? ", deep" : "")}. It is let go above {Math.Max(0, key.NextChange):0.0} mm."
            : key.NextChange > 3.8 ? "Not pressed. It has to come up first."
            : $"Not pressed. It is pressed at {key.NextChange:0.0} mm.";
        return $"{_depth:0.0} mm. {next}";
    }

    /// <summary>One set of settings, for a key or a pair of keys, and what it makes of the movement.</summary>
    private sealed class Trial(KeyPressSettings settings, bool isPair, string? mode, KeyPressSettings? second = null)
    {
        private readonly (KeyPressSettings, KeyPressSettings, bool, string?) _what = (settings, second ?? settings, isPair, mode);
        private readonly KeyPressModel _second = new(second ?? settings);
        private readonly KeyPairModel _pair = new(mode);

        public KeyPressModel First { get; } = new(settings);

        public bool[] Sent { get; private set; } = [false, false];

        public int[] Presses { get; } = [0, 0];

        public bool IsLike(Trial other) => _what == other._what;

        public void Clear() => Array.Clear(Presses);

        public void Move(double first, double second)
        {
            First.Move(first);
            _second.Move(isPair ? second : 0);
            (bool one, bool two) = _pair.Of(First.IsDown, _second.IsDown);
            Presses[0] += one && !Sent[0] ? 1 : 0;
            Presses[1] += two && !Sent[1] ? 1 : 0;
            Sent = [one, two];
        }
    }
}
