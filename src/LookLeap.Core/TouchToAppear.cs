namespace LookLeap.Core;

/// <summary>
/// Decides when the cursor should appear where the user is looking, inside
/// the display it is already on.
///
/// The idea is old (MAGIC pointing: Zhai, Morimoto and Ihde, CHI 1999) and
/// this is its cautious form. The eyes are always moving, so a cursor that
/// followed them would never hold still. The hand is different: when it
/// starts to move the mouse after a pause, the user wants the cursor, and by
/// then the eyes are almost always resting on the place it is wanted. So the
/// cursor is moved once, at that moment, and only when every sign points the
/// same way. Whenever one is missing nothing happens and the hand moves the
/// cursor as it always did.
///
/// A webcam's idea of where the user looks is coarse, and it is off by a
/// constant amount whenever the user sits a little differently than during
/// calibration. Two of the rules below are there for that reason: the look
/// must be far from the cursor not only on the display but also in what the
/// camera can tell apart, and it must have moved since the hand last put the
/// cursor down. Someone who has been looking at the cursor all along has not
/// moved their look, whatever the camera thinks that look is.
/// </summary>
internal sealed class TouchToAppear
{
    /// <summary>
    /// The mouse must have been still for this long before the hand's first
    /// movement counts as "reaching for the mouse". A mouse that pauses for
    /// less is in the middle of being used.
    /// </summary>
    public const double Rest = 0.6;
    /// <summary>
    /// The look must be at least this far from the cursor, as a share of the
    /// display's width. Nearer than that the hand gets there faster by
    /// itself, and the estimate is not fine enough to help.
    /// </summary>
    public const double MinimumDistance = 0.25;
    /// <summary>
    /// The look must also be this far from the cursor in units of the
    /// camera's own noise. On a display that the camera sees as small, a
    /// quarter of the width can be little more than the estimate's wobble.
    /// </summary>
    public const double MinimumNoiseUnits = 3.5;
    /// <summary>The cursor is not moved again this soon after a jump or after it was last brought to the look.</summary>
    public const double Quiet = 1.0;
    /// <summary>
    /// When steps come further apart than this, nobody knows what the mouse
    /// did in between, so nothing is read into it.
    /// </summary>
    public const double LongestStepGap = 1.0;

    /// <summary>When the previous step was, and how long the mouse had then been still.</summary>
    private (double Time, double SinceMove)? previous;
    /// <summary>When the assistant or the engine last moved the cursor.</summary>
    private double lastMoved = double.NegativeInfinity;
    /// <summary>True when the mouse moved between the previous step and this one.</summary>
    private bool handMoving;
    /// <summary>
    /// Where the user was looking while the hand last moved the cursor.
    /// Eyes go ahead of the hand, so this is where the cursor was put down.
    /// </summary>
    private (string ScreenID, double U, double V)? handLook;

    public void Reset()
    {
        previous = null;
        lastMoved = double.NegativeInfinity;
        handMoving = false;
        handLook = null;
    }

    /// <summary>
    /// Tell the decider that the cursor was just moved for the user (a jump
    /// to another display, or an appearance at the look).
    /// </summary>
    public void CursorWasMoved(double now)
    {
        lastMoved = now;
        // The cursor is no longer where the hand left it.
        handLook = null;
    }

    /// <summary>
    /// Watches the mouse. Call on every step, whether or not the switch is
    /// on, so that "had rested" is always known. True in the one step in
    /// which the mouse has begun to move after a rest.
    /// </summary>
    public bool HandHasJustReached(double now, HandActivity activity)
    {
        var before = previous;
        previous = (now, activity.SecondsSinceMouseMove);
        handMoving = false;
        if (before is not { } last || !(now > last.Time) || !(now - last.Time <= LongestStepGap)) return false;
        handMoving = activity.SecondsSinceMouseMove < now - last.Time;
        // Still at the previous step for long enough, and moved since then.
        return handMoving && last.SinceMove >= Rest;
    }

    /// <summary>
    /// The point at which the cursor should appear now, or null.
    /// <paramref name="reached"/> is what <see cref="HandHasJustReached"/> said
    /// for this step. Call before <see cref="NoteLook"/>.
    /// </summary>
    public ScreenPoint? Target(
        bool reached, double now, EngineContext environment, GazeReading? reading, PlaceModel places, bool jumped)
    {
        if (!reached || jumped || environment.Activity.MouseButtonDown
            || !(now - lastMoved >= Quiet)
            || reading is not { Fresh: true } seen || !seen.Estimate.Steady)
        {
            return null;
        }
        var look = seen.Estimate;
        // Only inside the display the cursor is on. Moving it to another
        // display is the engine's decision, with its own rules.
        if (environment.Layout.ScreenContaining(environment.Cursor) is not { } screen
            || screen.Id != look.ScreenID || !(screen.Frame.Width > 0)
            || !(look.Point.DistanceTo(environment.Cursor) >= MinimumDistance * screen.Frame.Width)
            || places.Model(screen.Id) is not { } place)
        {
            return null;
        }

        // Far enough for the camera to tell the two places apart.
        var cursorPlace = screen.Frame.Normalised(environment.Cursor);
        if (place.Model.NoiseUnits((look.U, look.V), cursorPlace, place.Region) is not { } apart
            || !(apart >= MinimumNoiseUnits))
        {
            return null;
        }

        // And the look has moved since the hand last put the cursor down.
        if (handLook is { } before && before.ScreenID == look.ScreenID)
        {
            var du = look.U - before.U;
            var dv = (look.V - before.V) * screen.Frame.Height / screen.Frame.Width;
            if (Math.Sqrt(du * du + dv * dv) < MinimumDistance) return null;
        }
        return look.Point;
    }

    /// <summary>
    /// Remembers where the user looks while the hand moves the mouse or holds
    /// its button. Call on every step, after <see cref="HandHasJustReached"/>
    /// and <see cref="Target"/>.
    /// </summary>
    public void NoteLook(GazeReading? reading, HandActivity activity)
    {
        if (!(handMoving || activity.MouseButtonDown) || reading is not { Fresh: true } seen) return;
        handLook = (seen.Estimate.ScreenID, seen.Estimate.U, seen.Estimate.V);
    }
}
