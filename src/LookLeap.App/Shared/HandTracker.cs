using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// Works out what the user's hands are doing without installing any keyboard
/// or mouse hook.
///
/// Windows offers one combined counter, "time since any input". This class is
/// given that counter, the cursor position and the state of the mouse buttons
/// each time a camera frame has been analysed, and tells mouse movement from
/// everything else: the cursor is somewhere else than at the last sample,
/// the app did not put it there, and the system saw input in between, so a
/// hand moved the mouse. Input without cursor movement is typing (or a click
/// or the wheel). No key or click content is ever seen.
///
/// Pure arithmetic: the Windows calls live in HandMonitor, and this class is
/// tested on any machine.
/// </summary>
internal sealed class HandTracker
{
    /// <summary>The system's input clock ticks in steps of up to 16 ms; allow for that when comparing times.</summary>
    private const double ClockSlack = 0.05;

    private (int X, int Y)? _lastCursor;
    private double _lastSample = double.NegativeInfinity;
    private double _lastMouseMove = double.NegativeInfinity;
    private double _lastOtherInput = double.NegativeInfinity;
    private double _lastInputSeen = double.NegativeInfinity;

    /// <summary>
    /// The app itself has just put the cursor at (x, y). The next sample must
    /// not mistake that for the user's hand.
    /// </summary>
    public void NoteOwnMove(int x, int y)
    {
        _lastCursor = (x, y);
    }

    /// <summary>Feeds one observation and returns what the hands are doing as of now.</summary>
    /// <param name="now">Seconds on the app's steady clock.</param>
    /// <param name="secondsSinceAnyInput">The system's "time since any keyboard or mouse input".</param>
    /// <param name="mouseButtonDown">True while any mouse button is held (a click or a drag in progress).</param>
    /// <param name="keyDown">True while a key is held; only looked for in scroll mode.</param>
    /// <param name="ownScrolling">
    /// The app is sending wheel events, which can hide the user's input from
    /// the system's counter: a cursor that changed place then counts as the hand.
    /// </param>
    public HandActivity Sample(
        double now, int cursorX, int cursorY, double secondsSinceAnyInput, bool mouseButtonDown,
        bool keyDown = false, bool ownScrolling = false)
    {
        var inputAt = now - secondsSinceAnyInput;
        var newInput = inputAt > _lastInputSeen + ClockSlack;
        var moved = _lastCursor is { } last && (last.X != cursorX || last.Y != cursorY);
        // A cursor that changed place although the system saw no input since
        // the last sample was moved by a program, not by a hand.
        var byHand = moved && (ownScrolling || inputAt >= _lastSample - ClockSlack);

        if (byHand)
        {
            // The movement happened after the last sample and no later than
            // the last input the system saw.
            var at = ownScrolling ? now : Math.Min(now, Math.Max(inputAt, _lastSample));
            if (at > _lastMouseMove) _lastMouseMove = at;
        }
        else if (newInput && double.IsFinite(inputAt))
        {
            // Input that left the cursor where it was: a key, a click, the wheel.
            _lastOtherInput = Math.Min(inputAt, now);
        }

        if (keyDown) _lastOtherInput = now;

        if (inputAt > _lastInputSeen) _lastInputSeen = inputAt;
        _lastSample = now;
        _lastCursor = (cursorX, cursorY);

        return new HandActivity(
            SecondsSinceMouseMove: now - _lastMouseMove,
            SecondsSinceKey: now - _lastOtherInput,
            MouseButtonDown: mouseButtonDown);
    }
}
