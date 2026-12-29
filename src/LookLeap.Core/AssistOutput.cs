namespace LookLeap.Core;

/// <summary>What the app should do after one step of <see cref="LookLeapAssistant"/>.</summary>
public sealed record AssistOutput
{
    /// <summary>
    /// The engine's answer, unchanged, except that the jump's point is the
    /// place the user is looking at when "land where I look" applies.
    /// </summary>
    public required EngineOutput Engine { get; init; }
    /// <summary>Set when the cursor should appear here now, inside the display it is on.</summary>
    public ScreenPoint? Warp { get; init; }
    /// <summary>
    /// Lines to scroll in this step. Positive moves the page down (reveals
    /// what is below), negative moves it up. A fraction of a line is normal.
    /// </summary>
    public double ScrollLines { get; init; }
    /// <summary>Scroll mode is on: show the indicator.</summary>
    public bool Scrolling { get; init; }
    /// <summary>
    /// Where on a display the user appears to be looking, when that can be
    /// trusted: for the live preview and for "send window".
    /// </summary>
    public GazeEstimate? Gaze { get; init; }
    /// <summary>The display the user is clearly facing, if any.</summary>
    public string? FacingScreenID { get; init; }
    /// <summary>How soon the next frame should be analysed.</summary>
    public required double NextInterval { get; init; }
    /// <summary>
    /// False while blinks have to be seen: a frame that looks like the one
    /// before may differ in nothing but the eyelids, so every frame must be
    /// analysed instead of answered from the last analysis.
    /// </summary>
    public bool AllowStillFrameReuse { get; init; } = true;
}

/// <summary>How often the assistant did something, for the panel.</summary>
/// <param name="GazeLandings">Jumps that landed where the user was looking.</param>
/// <param name="Warps">Times the cursor was brought to the look when the hand reached for the mouse.</param>
/// <param name="ScrollSessions">Times scroll mode was started.</param>
/// <param name="Follows">Times the cursor followed the look to another place on its display.</param>
public readonly record struct AssistStats(int GazeLandings = 0, int Warps = 0, int ScrollSessions = 0, int Follows = 0);
