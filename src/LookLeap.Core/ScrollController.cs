namespace LookLeap.Core;

/// <summary>
/// Scroll mode: once it is on, looking lower than at the start scrolls down,
/// looking higher scrolls up, and the further the look is from where it
/// started the faster the page moves.
///
/// The start is the reference because that is where the user was reading
/// when they asked to scroll. Around it lies a zone in which nothing moves,
/// so that reading on, with the small movements that takes, holds the page
/// still.
/// </summary>
internal sealed class ScrollController
{
    /// <summary>Nothing scrolls while the look is within this share of the display's height of where it was at the start.</summary>
    public const double DeadZone = 0.10;
    /// <summary>The speed is highest once the look is this far beyond that zone.</summary>
    public const double FullSpeedAfter = 0.35;
    /// <summary>
    /// How far the zone reaches on a display where the camera tells high from
    /// low less well: this many units of the camera's noise, but never more
    /// than <see cref="WidestDeadZone"/>. Otherwise the wobble alone would move the page.
    /// </summary>
    public const double DeadZoneNoiseUnits = 1.0;
    public const double WidestDeadZone = 0.25;
    /// <summary>
    /// Lines per second at the highest speed. A page of text is some fifty
    /// lines, so this is a page in under two seconds.
    /// </summary>
    public const double Fastest = 30.0;
    /// <summary>
    /// Scroll mode ends when the user has not been seen looking at the
    /// display for this long: the face is lost, or turned away.
    /// </summary>
    public const double LostAfter = 1.0;
    /// <summary>During a shorter gap (a blink, a lost frame) the page keeps the speed it had; after that it waits.</summary>
    public const double CoastFor = 0.25;
    /// <summary>
    /// One step never scrolls for more than this much time, so that a frame
    /// that arrives late cannot throw the page.
    /// </summary>
    public const double LongestStep = 0.1;
    /// <summary>
    /// Scroll mode starts only when mouse and keyboard have been still this
    /// long: it is for reading with the hands off, and a touch ends it anyway.
    /// </summary>
    public const double HandsOffFor = 0.5;
    /// <summary>
    /// For this long after the start nothing scrolls and "where the eyes were
    /// at the start" is still being taken: the eyes have only just opened
    /// after the second blink, and a firm blink often comes with a small nod.
    /// </summary>
    public const double SettleTime = 0.3;

    private (string ScreenID, double StartHeight, double StartedAt)? session;
    private double lastSeen;
    private double previousStep;
    private double speed;
    private double zone = DeadZone;

    public bool IsScrolling => session is not null;
    public string? ScreenID => session?.ScreenID;
    public double? StartedAt => session?.StartedAt;

    /// <param name="noiseUnits">How many units of noise lie between the top and the bottom of the display.</param>
    public void Start(string screenID, double height, double noiseUnits, double now)
    {
        var needed = noiseUnits > 0 ? DeadZoneNoiseUnits / noiseUnits : WidestDeadZone;
        zone = Numbers.Min(Numbers.Max(DeadZone, needed), WidestDeadZone);
        session = (screenID, height, now);
        lastSeen = now;
        previousStep = now;
        speed = 0;
    }

    public void Stop()
    {
        session = null;
        speed = 0;
    }

    /// <summary>
    /// Lines per second for a look offset display-heights below (positive)
    /// or above (negative) the start. Slow just outside the dead zone, where
    /// the user is still reading, and rising steeply further out.
    /// </summary>
    public static double LinesPerSecond(double offset, double deadZone = DeadZone)
    {
        var beyond = Math.Abs(offset) - deadZone;
        if (!(beyond > 0)) return 0;
        var part = Numbers.Min(beyond / FullSpeedAfter, 1);
        var size = Fastest * part * part;
        return offset < 0 ? -size : size;
    }

    /// <summary>
    /// One step of scroll mode. <paramref name="reading"/> is this step's
    /// estimate of the look. Returns the lines to scroll now; positive moves
    /// the page down. Ends the mode itself when the user has not been seen for too long.
    /// </summary>
    public double Step(GazeReading? reading, double now)
    {
        if (session is not { } current) return 0;
        var elapsed = Numbers.Min(Numbers.Max(now - previousStep, 0), LongestStep);
        previousStep = now;
        if (reading is { Fresh: true } seen && seen.Estimate.ScreenID == current.ScreenID)
        {
            lastSeen = now;
            if (now - current.StartedAt < SettleTime)
            {
                session = current with { StartHeight = seen.Height };
                speed = 0;
            }
            else
            {
                speed = LinesPerSecond(seen.Height - current.StartHeight, zone);
            }
        }
        else if (now - lastSeen >= LostAfter)
        {
            Stop();
            return 0;
        }
        else if (now - lastSeen > CoastFor)
        {
            speed = 0;
        }
        return speed * elapsed;
    }
}
