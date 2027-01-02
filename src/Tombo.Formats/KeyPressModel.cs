namespace Tombo.Formats;

/// <summary>What decides when a key counts as pressed. Distances are in millimetres.</summary>
/// <param name="DeepPress">Where a second action starts, or null.</param>
public sealed record KeyPressSettings(double Press, RapidTriggerSettings? RapidTrigger = null, double? DeepPress = null);

/// <summary>
/// Says when a key counts as pressed while it moves, in the same way as the keyboard, see docs/firmware.md. It only shows what settings
/// would do: the keyboard itself decides about what is typed.
/// </summary>
public sealed class KeyPressModel
{
    public const double Travel = 4.0;
    private const int Deepest = 38, NearBottom = 37, NearTop = 2;
    private readonly KeyPressSettings _settings;
    private int _turn; // the deepest point since it was pressed, or the highest since it was let go, in tenths
    private bool _isContinuing;

    public KeyPressModel(KeyPressSettings settings) => _settings = settings;

    public bool IsDown { get; private set; }

    /// <summary>Whether it is past its deep press. Never with Rapid Trigger: the keyboard can't do both.</summary>
    public bool IsDeep { get; private set; }

    /// <summary>Where it would change next: be let go while it is down, or count as pressed while it is up. In millimetres.</summary>
    public double NextChange => _settings.RapidTrigger is not { } rapid ? IsDown ? _settings.Press - 0.1 : _settings.Press
        : IsDown ? Math.Max(rapid.IsContinuous ? 0 : Start / 10.0, (_turn / 10.0) - rapid.Release)
        : _isContinuing || _turn >= Start ? (_turn / 10.0) + rapid.Press : Start / 10.0;

    private int Start => Tenths(_settings.Press);

    /// <summary>Moves the key to this depth.</summary>
    public void Move(double millimetres)
    {
        if (_settings.RapidTrigger is { } rapid)
        {
            MoveWithRapidTrigger(Math.Clamp((int)Math.Floor((millimetres * 10) + 1e-6), 0, Deepest), rapid);
            return;
        }

        IsDown = IsDown ? millimetres >= _settings.Press - 0.1 : millimetres > _settings.Press;
        IsDeep = IsDown && _settings.DeepPress is { } deep && (IsDeep ? millimetres >= deep - 0.1 : millimetres > deep);
    }

    private void MoveWithRapidTrigger(int at, RapidTriggerSettings rapid)
    {
        at = at < NearTop ? 0 : at; // the keyboard takes anything above this as not pressed
        int press = Tenths(rapid.Press), release = Tenths(rapid.Release);
        IsDeep = false;
        if (IsDown)
        {
            if (at < Start && !_isContinuing)
            {
                (IsDown, _turn) = (false, 0);
            }
            else if (at < NearBottom && _turn - release >= at)
            {
                (IsDown, _turn) = (false, at);
            }
            else
            {
                _turn = Math.Max(_turn, at);
            }

            return;
        }

        if (_isContinuing ? at == 0 : at < Start)
        {
            (_turn, _isContinuing) = (0, false);
        }
        else if (_isContinuing || _turn >= Start ? at >= _turn + press : true)
        {
            (IsDown, _turn, _isContinuing) = (true, at, rapid.IsContinuous);
        }
        else
        {
            _turn = Math.Min(_turn, at);
        }
    }

    private static int Tenths(double millimetres) => (int)Math.Round(millimetres * 10);
}

/// <summary>Which of two keys is sent while both are down. With FlashTap off, each is sent for itself.</summary>
/// <param name="mode">"last", "first" or "neutral", or null without FlashTap.</param>
public sealed class KeyPairModel(string? mode)
{
    private bool? _isSecondFirst; // the one that was pressed first, while any is down

    public (bool First, bool Second) Of(bool isFirstDown, bool isSecondDown)
    {
        if (!isFirstDown || !isSecondDown)
        {
            _isSecondFirst = isFirstDown ? false : isSecondDown ? true : null;
            return (isFirstDown, isSecondDown);
        }

        bool isSecondFirst = _isSecondFirst ??= false;
        return mode switch
        {
            null => (true, true),
            "last" => (isSecondFirst, !isSecondFirst),
            "first" => (!isSecondFirst, isSecondFirst),
            _ => (false, false),
        };
    }
}

/// <summary>
/// The distance a key has moved for how strong its signal is, which grows much faster near the bottom. A fit of its own that is right to about 0.1 mm
/// for most keys, and to 0.3 mm for the long ones, which have tables of their own in the firmware.
/// </summary>
public static class KeyTravel
{
    private const double Stretch = 1.42, Bend = 0.048;

    /// <param name="signal">From 0 at rest to 1 at the calibrated bottom.</param>
    public static double Millimetres(double signal) => Math.Min(KeyPressModel.Travel, Stretch * Math.Log(1 + (Math.Clamp(signal, 0, 1) / Bend)));

    public static double Signal(double millimetres) => Bend * (Math.Exp(Math.Max(0, millimetres) / Stretch) - 1);

    /// <summary>The depth of a key that is part of the controller.</summary>
    /// <param name="sent">What the controller says, from 0 to 1. With the curve "linear".</param>
    /// <param name="press">The key's press distance, where that starts.</param>
    public static double FromController(double sent, double press)
    {
        double start = Signal(press);
        return sent <= 0 ? 0 : Millimetres(start + (sent * (1 - start)));
    }

    /// <summary>The opposite of <see cref="FromController"/>.</summary>
    public static double ToController(double millimetres, double press)
    {
        double start = Signal(press);
        return Math.Clamp((Signal(millimetres) - start) / (1 - start), 0, 1);
    }
}
