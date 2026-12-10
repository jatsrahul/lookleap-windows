using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// When may a frame in which nothing moved be answered with the last reading
/// instead of a new analysis? Only while the user rests: on the cursor's own
/// display, looking away from the screens, or gone. Never while a look is
/// being confirmed or a jump has just happened, when every frame has to be
/// measured afresh.
/// </summary>
internal static class RestingRule
{
    /// <summary>
    /// "No face" counts as resting only after this many seconds without one.
    /// The face analysis on Windows cannot read a head that is turned very
    /// far, although the person is still in the picture. Coming back from
    /// such a turn can change so little of the picture that it would pass
    /// for "nothing moved", and the face would go unread for up to a second.
    /// So for the first seconds after a face was lost every frame is still
    /// analysed; after that the engine itself asks for only three a second.
    /// </summary>
    public const double FaceLostGrace = 3.0;

    /// <param name="secondsSinceFace">Seconds since a face was last measured.</param>
    public static bool IsResting(EngineOutput output, double secondsSinceFace)
    {
        if (output.Jump is not null || output.PendingScreen is not null) return false;
        return output.Hold switch
        {
            HoldReason.AlreadyThere or HoldReason.LookingAway => true,
            HoldReason.NoFace => secondsSinceFace > FaceLostGrace,
            _ => false,
        };
    }
}
