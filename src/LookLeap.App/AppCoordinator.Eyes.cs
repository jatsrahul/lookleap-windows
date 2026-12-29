using LookLeap.Core;

namespace LookLeap.App;

// The eye features: what a step of the assistant asks for (moving the cursor,
// scrolling), the two shortcuts that go with them, and the warning that the
// calibration in use is too coarse for them.
internal sealed partial class AppCoordinator
{
    /// <summary>"Send window" acts on an output no older than this; an older one says nothing about where the user faces now.</summary>
    public const double OutputFreshness = 1.5;

    private readonly Pill _scrollPill = new();
    private readonly Pill _notePill = new();
    private readonly ScrollAccumulator _lines = new();
    private bool _scrolling;
    private double _scrollEndedAt = double.NegativeInfinity;
    /// <summary>When <see cref="_lastOutput"/> arrived.</summary>
    private double _lastOutputTime = double.NegativeInfinity;

    public bool SendWindowRegistered { get; private set; }
    public bool ScrollHotKeyRegistered { get; private set; }

    /// <summary>A switch is on that needs nine dots per display, and the calibration in use has fewer.</summary>
    public bool EyesHeldBack => _assistant.IsHeldBackByCalibration;

    /// <summary>Carries out what one step of the assistant asks for.</summary>
    private void Apply(AssistOutput output)
    {
        if (output.Engine.Jump is { } jump)
        {
            var landed = MoveCursor(jump.Point);
            if (landed is { } at)
            {
                JumpCount++;
                if (Settings.FocusWindowAfterJump) WindowMover.FocusWindowAt(at);
                if (Settings.ShowJumpHighlight) _ring.Flash(at);
            }
            _autotest?.NoteJump(jump.ScreenID, jump.Point);
        }
        else if (output.Warp is { } point)
        {
            // The cursor appears where the user looks, inside its display.
            if (MoveCursor(point) is { } at && Settings.ShowJumpHighlight) _ring.Flash(at);
        }

        if (!output.Scrolling)
        {
            if (_scrolling) StopScrolling();
            return;
        }
        if (!_scrolling)
        {
            _scrolling = true;
            _lines.Reset();
            _notePill.Hide();
        }
        var whole = _lines.Add(output.ScrollLines);
        var posted = whole != 0 && ScrollPoster.Post(whole);
        if (posted) _hands.NoteOwnScroll();
        if (CursorController.Location() is { } cursor) _scrollPill.Show(PanelText.ScrollPill, cursor, _layout);
        _autotest?.NoteScroll(whole, posted);
    }

    /// <summary>Moves the cursor as LookLeap's own doing. Returns where it landed, or null when Windows refused.</summary>
    private ScreenPoint? MoveCursor(ScreenPoint target)
    {
        var move = CursorController.Warp(target);
        if (move.Landed is { } landed) _hands.NoteOwnMove(landed);
        _cursorRefusedAt = move.Accepted ? double.NegativeInfinity : AppInfo.Now;
        return move.Accepted ? move.Landed ?? target : null;
    }

    /// <summary>Scroll mode is over, or nothing is being watched any more.</summary>
    private void StopScrolling()
    {
        if (_scrolling) _scrollEndedAt = AppInfo.Now;
        _scrolling = false;
        _lines.Reset();
        _scrollPill.Hide();
    }

    /// <summary>The scroll shortcut: starts scroll mode, or ends it.</summary>
    public void ToggleScroll()
    {
        if (_disposed || !Settings.Enabled || !Settings.BlinkScroll || _calibration is not null) return;
        if (EyesHeldBack)
        {
            Say(PanelText.HeldBack);
            return;
        }
        // The shortcut's own keys can end scroll mode a moment before the
        // shortcut arrives here; that press meant "stop" and has done so.
        if (!_scrolling && AppInfo.Now - _scrollEndedAt < 0.4) return;
        if (_camera.IsRunning) _assistant.ToggleScroll();
    }

    /// <summary>The "send window" shortcut: the window in front goes to the display the user is facing.</summary>
    public void SendWindowToFacedDisplay()
    {
        if (_disposed || !Settings.SendWindowHotkey || _calibration is not null) return;
        var output = AppInfo.Now - _lastOutputTime <= OutputFreshness ? _lastOutput : null;
        var id = output?.FacingScreenID ?? output?.Gaze?.ScreenID;
        if (id is null || _layout.ScreenWithID(id) is not { } target)
        {
            Say(PanelText.FacingUnknown);
            return;
        }
        var why = WindowMover.SendFrontWindow(target, _layout) switch
        {
            SendOutcome.NoWindow => PanelText.NoWindow,
            SendOutcome.AlreadyThere => PanelText.AlreadyThere,
            SendOutcome.Refused => PanelText.MoveRefused,
            _ => null,
        };
        if (why is not null) Say(why);
    }

    /// <summary>A short note in a pill near the cursor.</summary>
    private void Say(string text)
    {
        if (CursorController.Location() is { } cursor) _notePill.Flash(text, cursor, _layout);
    }

    /// <summary>The button on the Eyes card: everything on. A calibration that is too coarse is then pointed out.</summary>
    public void TurnOnAllEyeFeatures() => UpdateSettings(settings => settings with
    {
        JumpTarget = JumpTarget.Gaze, WarpOnTouch = true, FollowInside = true, BlinkScroll = true,
        SendWindowHotkey = true, FocusWindowAfterJump = true,
    });

    /// <summary>True when a switch that needs the finer calibration has just been turned on.</summary>
    private static bool TurnedOnPreciseFeature(LookLeapSettings before, LookLeapSettings after) =>
        (after.JumpTarget == JumpTarget.Gaze && before.JumpTarget != JumpTarget.Gaze)
        || (after.WarpOnTouch && !before.WarpOnTouch)
        || (after.FollowInside && !before.FollowInside)
        || (after.BlinkScroll && !before.BlinkScroll);

    /// <summary>The warning at start is still owed; it is given once, when the calibration is first known.</summary>
    private bool _warnAtStart;

    private void WarnAtStartIfDue()
    {
        if (_disposed || !_warnAtStart || CurrentProfile is null) return;
        _warnAtStart = false;
        WarnIfHeldBack();
    }

    /// <summary>Says that the eye features are waiting for a new calibration, and offers it.</summary>
    private void WarnIfHeldBack()
    {
        // Not in a test run: there is nobody to answer.
        if (_disposed || _autotest is not null || TestMode.Options.IsActive || _calibration is not null
            || !EyesHeldBack || _layout.Screens.Count < 2)
        {
            return;
        }
        if (MessageDialog.BringOpenDialogToFront()) return;
        ClosePanel();
        if (MessageDialog.Ask(
                Mood.Attention, PanelText.HeldBackTitle, PanelText.HeldBackBody, PanelText.CalibrateNow, PanelText.Later))
        {
            StartCalibration();
        }
    }
}
