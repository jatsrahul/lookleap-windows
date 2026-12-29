namespace LookLeap.Core;

/// <summary>
/// Decides when the cursor should follow the look to another place on the
/// display it is already on.
///
/// The eyes never hold still, so a cursor tied to them would never hold still
/// either. This moves it in steps: the look has to come to rest somewhere
/// clearly different from where it was, with the hands off the mouse and the
/// keyboard, and then the cursor is moved there once. After that it stays put
/// until the look comes to rest somewhere else.
///
/// What is compared is the look with the look before, not the look with the
/// cursor. A camera's idea of where someone looks is off by a constant amount
/// whenever they sit a little differently, and that amount drops out of a
/// difference. It is also why a cursor that the hand has corrected is left
/// where the hand put it.
/// </summary>
internal sealed class FollowInsideRule
{
    /// <summary>The look must have moved at least this far, as a share of the display's width.</summary>
    public const double MinimumMove = 0.16;
    /// <summary>…and the cursor must be at least this far from it; nearer is near enough.</summary>
    public const double MinimumDistance = 0.12;
    /// <summary>The two places must also be this far apart in what the camera can tell apart, in units of noise.</summary>
    public const double MinimumNoiseUnits = 2.5;
    /// <summary>Hands off the mouse and the keyboard for this long.</summary>
    public const double HandsOffFor = 1.0;
    /// <summary>The cursor is not moved again sooner than this.</summary>
    public const double Quiet = 0.5;

    /// <summary>
    /// Where the user looked when the cursor was last put somewhere, by this
    /// or by the hand. Null when that is not known.
    /// </summary>
    private (string ScreenID, double U, double V)? before;
    private double lastMoved = double.NegativeInfinity;

    public void Reset()
    {
        before = null;
        lastMoved = double.NegativeInfinity;
    }

    /// <summary>
    /// The cursor was just moved by something else than the hand: a jump, or
    /// an appearance at the look. The look may still be settling, so the
    /// next resting look is compared with the cursor itself.
    /// </summary>
    public void CursorWasMoved(double now)
    {
        before = null;
        lastMoved = now;
    }

    /// <summary>
    /// The hand is moving the mouse: where the user looks now belongs to
    /// where the hand puts the cursor.
    /// </summary>
    public void NoteHand(GazeReading? reading)
    {
        if (reading is not { Fresh: true } seen) return;
        before = (seen.Estimate.ScreenID, seen.Estimate.U, seen.Estimate.V);
    }

    /// <summary>The point the cursor should move to now, or null.</summary>
    public ScreenPoint? Target(double now, EngineContext environment, GazeReading? reading, PlaceModel places)
    {
        var hand = environment.Activity;
        if (hand.MouseButtonDown
            || !(Numbers.Min(hand.SecondsSinceMouseMove, hand.SecondsSinceKey) >= HandsOffFor)
            || !(now - lastMoved >= Quiet)
            || reading is not { Fresh: true } seen || !seen.Estimate.Steady)
        {
            return null;
        }
        var look = seen.Estimate;
        if (environment.Layout.ScreenContaining(environment.Cursor) is not { } screen
            || screen.Id != look.ScreenID || !(screen.Frame.Width > 0)
            || places.Model(screen.Id) is not { } place
            || !(look.Point.DistanceTo(environment.Cursor) >= MinimumDistance * screen.Frame.Width))
        {
            return null;
        }

        var from = before is { } known && known.ScreenID == screen.Id
            ? (known.U, known.V)
            : screen.Frame.Normalised(environment.Cursor);
        var du = look.U - from.Item1;
        var dv = (look.V - from.Item2) * screen.Frame.Height / screen.Frame.Width;
        if (!(Math.Sqrt(du * du + dv * dv) >= MinimumMove)
            || place.Model.NoiseUnits((look.U, look.V), from, place.Region) is not { } apart
            || !(apart >= MinimumNoiseUnits))
        {
            return null;
        }
        before = (screen.Id, look.U, look.V);
        lastMoved = now;
        return look.Point;
    }
}
