namespace LookLeap.Core;

/// <summary>
/// The rules that turn "the user seems to be looking at screen B" into at most
/// one cursor jump.
/// </summary>
/// <param name="Dwell">The look has to last this long before the cursor moves.</param>
/// <param name="Cooldown">No second jump sooner than this after a jump.</param>
/// <param name="MouseGrace">No jump while the user moved the mouse this recently: the hand always wins.</param>
/// <param name="TypingGrace">No jump while the user typed this recently. 0 turns the rule off.</param>
/// <param name="GapTolerance">
/// Frames without a clear answer (a blink, a blurred frame) are tolerated for this long
/// without restarting the dwell.
/// </param>
/// <param name="MinSeparation">
/// The looked-at screen has to be nearer than the runner-up by this many units of measurement
/// noise (see <see cref="Classification.Separation"/>), so that looking at the bezel between
/// two screens does nothing.
/// </param>
/// <param name="RespectLookAway">Ignore frames where the user looks away from every screen.</param>
public sealed record SwitchConfig(
    double Dwell = 0.2, double Cooldown = 0.6, double MouseGrace = 1.0, double TypingGrace = 0,
    double GapTolerance = 0.25, double MinSeparation = 1.5, bool RespectLookAway = true);

/// <summary>What the user's hands are doing, as far as the operating system tells us.</summary>
public sealed record HandActivity(
    double SecondsSinceMouseMove = double.PositiveInfinity,
    double SecondsSinceKey = double.PositiveInfinity,
    bool MouseButtonDown = false)
{
    public static readonly HandActivity Idle = new();
}

/// <summary>Why the cursor is staying where it is.</summary>
public enum HoldReason
{
    NoFace,
    LookingAway,
    Uncertain,
    AlreadyThere,
    Dwelling,
    Dragging,
    MouseInUse,
    Typing,
    CoolingDown,
}

/// <summary>Either "stay" with a reason, or "jump" with the screen to jump to.</summary>
public readonly record struct Decision
{
    private Decision(HoldReason? holdReason, string? jumpTo)
    {
        HoldReason = holdReason;
        JumpTo = jumpTo;
    }

    /// <summary>Why the cursor stays; null for a jump.</summary>
    public HoldReason? HoldReason { get; }
    /// <summary>The screen to jump to; null while the cursor stays.</summary>
    public string? JumpTo { get; }
    public bool IsJump => JumpTo is not null;

    public static Decision Hold(HoldReason reason) => new(reason, null);
    public static Decision Jump(string to) => new(null, to);
}

public sealed class SwitchDecider
{
    private string? candidate;
    private double candidateSince;
    private double lastSupport;
    private double lastJump = double.NegativeInfinity;
    /// <summary>The screen the cursor was on before the last jump.</summary>
    private string? lastLeft;

    public SwitchDecider(SwitchConfig? config = null)
    {
        Config = config ?? new SwitchConfig();
    }

    public SwitchConfig Config { get; set; }

    /// <summary>The screen the user appears to be turning to, if any.</summary>
    public string? PendingScreen => candidate;

    /// <summary>0...1: how much of the dwell has elapsed for the pending screen.</summary>
    public double DwellProgress(double now)
    {
        if (candidate is null) return 0;
        if (!(Config.Dwell > 0)) return 1;
        return Numbers.Min(Numbers.Max((now - candidateSince) / Config.Dwell, 0), 1);
    }

    public void Reset()
    {
        candidate = null;
    }

    private void ExpireIfStale(double now)
    {
        if (candidate is not null && now - lastSupport > Config.GapTolerance) candidate = null;
    }

    /// <summary>Feeds one frame. <paramref name="classification"/> is null when no face was found.</summary>
    public Decision Step(double now, Classification? classification, string? cursorScreenID, HandActivity activity)
    {
        if (classification is not { } c)
        {
            ExpireIfStale(now);
            return Decision.Hold(HoldReason.NoFace);
        }
        if (Config.RespectLookAway && c.Away)
        {
            ExpireIfStale(now);
            return Decision.Hold(HoldReason.LookingAway);
        }
        if (!(c.OnScreen && c.Separation >= Config.MinSeparation))
        {
            ExpireIfStale(now);
            return Decision.Hold(HoldReason.Uncertain);
        }
        if (c.Best == cursorScreenID)
        {
            candidate = null;
            return Decision.Hold(HoldReason.AlreadyThere);
        }
        if (candidate != c.Best)
        {
            candidate = c.Best;
            candidateSince = now;
        }
        lastSupport = now;
        if (now - candidateSince < Config.Dwell) return Decision.Hold(HoldReason.Dwelling);
        // The look is deliberate. The remaining rules keep the pending screen,
        // so the jump happens as soon as the hands are out of the way.
        if (activity.MouseButtonDown) return Decision.Hold(HoldReason.Dragging);
        if (activity.SecondsSinceMouseMove < Config.MouseGrace) return Decision.Hold(HoldReason.MouseInUse);
        if (Config.TypingGrace > 0 && activity.SecondsSinceKey < Config.TypingGrace)
        {
            return Decision.Hold(HoldReason.Typing);
        }
        // The cooldown stops ping-pong between two screens. Carrying on to a
        // third screen (a head turn that swept across the middle one) is not
        // ping-pong and is not delayed.
        if (c.Best == lastLeft && now - lastJump < Config.Cooldown) return Decision.Hold(HoldReason.CoolingDown);
        lastJump = now;
        lastLeft = cursorScreenID;
        candidate = null;
        return Decision.Jump(c.Best);
    }
}
