namespace LookLeap.Core;

/// <summary>
/// Where on a display the user appears to be looking.
///
/// This is an area, not a spot. The measurements say how the head (and, when
/// the calibration found them useful, the eyes) are turned, and the
/// calibration says what that looked like for nine known places on the
/// display. A webcam cannot do better than a few centimetres at arm's length,
/// so the estimate is good for "the right part of the screen" and no more.
/// </summary>
/// <param name="Point">In the layout's coordinates, whole points, a few points inside the display.</param>
/// <param name="U">0...1 across the display, left to right.</param>
/// <param name="V">0...1 down the display, top to bottom.</param>
/// <param name="Steady">
/// True when the look has stayed within a small radius long enough to act on.
/// While it is false the user is still on the way somewhere.
/// </param>
public sealed record GazeEstimate(string ScreenID, ScreenPoint Point, double U, double V, bool Steady);
