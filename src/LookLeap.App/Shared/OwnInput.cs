namespace LookLeap.App;

/// <summary>
/// Tells the user's input from the app's own scrolling.
///
/// Windows keeps one time, "the last input", and the wheel events the app
/// sends in scroll mode set it just as a hand would. Without this the app
/// would take its own scrolling for a touch and end scroll mode at once. So
/// when the last input falls at the time of the app's own latest event, it is
/// counted as the app's, and the hand's last input stays what it was before.
/// Only arithmetic, so it is tested on any machine.
///
/// A touch that the app's next event overwrites is not seen here; in scroll
/// mode the app therefore also watches the cursor and whether a key or a
/// button is down.
/// </summary>
internal sealed class OwnInputFilter
{
    /// <summary>Two times count as the same event when they differ by no more than this.</summary>
    public const double Tolerance = 0.12;

    private double _lastPost = double.NegativeInfinity;
    private double _realInputAt = double.NegativeInfinity;

    /// <summary>The app has just sent a wheel event.</summary>
    public void NotePost(double now) => _lastPost = now;

    /// <summary>True when the app has sent an event within the last <paramref name="seconds"/>.</summary>
    public bool PostedWithin(double now, double seconds) => now - _lastPost <= seconds;

    /// <summary>
    /// Seconds since the user's own last input, given Windows' "seconds since
    /// any input" read at <paramref name="now"/>.
    /// </summary>
    public double SecondsSinceRealInput(double now, double secondsSinceAnyInput)
    {
        var inputAt = now - secondsSinceAnyInput;
        if (Math.Abs(inputAt - _lastPost) > Tolerance) _realInputAt = inputAt;
        return now - _realInputAt;
    }
}
