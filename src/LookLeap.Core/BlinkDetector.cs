namespace LookLeap.Core;

/// <summary>
/// One blink as the camera saw it: from the moment the eyes fell shut to the
/// moment they were open again.
/// </summary>
internal readonly record struct Blink(double Start, double End)
{
    public double Duration => End - Start;
}

/// <summary>
/// Finds blinks in the readings of how open the eyes are.
///
/// A reading means little by itself: eyes differ, the camera sits at
/// different heights, and the lids come down a good way whenever the eyes
/// look down. So every reading is compared with what "open" has been lately
/// for this person, and a blink is a fall well below that which is quick and
/// is over again within a second. Lids that come down slowly, or come down
/// and stay down, are eyes looking down, not a blink.
///
/// Readings arrive 20 or 30 times a second, and a blink lasts only a few of
/// them. To time it better than one frame allows, the moments at which the
/// readings crossed the "shut" and "open again" levels are worked out
/// between the two frames on either side of each crossing.
/// </summary>
internal sealed class BlinkDetector
{
    /// <summary>The eyes count as shut below this share of their usual openness…</summary>
    public const double ClosedLevel = 0.55;
    /// <summary>
    /// …and as open again above this one. The gap between the two keeps a
    /// reading that hovers at one level from counting as many blinks.
    /// </summary>
    public const double ReopenedLevel = 0.65;
    /// <summary>A reading at or above this share is an ordinary open eye.</summary>
    public const double OpenLevel = 0.80;
    /// <summary>
    /// A blink shuts the eyes in about a tenth of a second. A fall from open
    /// to shut that takes longer than this is the lids following the eyes downward.
    /// </summary>
    public const double SlowestClosing = 0.20;
    /// <summary>
    /// Eyes that stay shut longer than this are not blinking: they are looking
    /// down, or resting. What they read now becomes the new "usual".
    /// </summary>
    public const double LongestClosure = 0.80;
    /// <summary>
    /// A blink is only timed when the readings around and inside it are no
    /// further apart than this. Across a longer hole (glare on glasses, lost
    /// frames) nobody knows when the eyes shut or opened.
    /// </summary>
    public const double LongestUnknown = 0.12;
    /// <summary>How quickly "usual openness" follows readings above it…</summary>
    public const double RisingTime = 0.5;
    /// <summary>
    /// …and readings below it. Slower, so that the start of a blink does not
    /// pull it down, but quick enough to follow eyes that settle lower.
    /// </summary>
    public const double FallingTime = 2.0;
    /// <summary>After this long without a reading the usual openness is taken afresh.</summary>
    public const double StaleAfter = 5.0;
    /// <summary>An ordinary blink is over within this time of the eyes falling shut.</summary>
    public const double OrdinaryBlink = 0.4;

    /// <summary>What open eyes have been reading lately.</summary>
    private double? usual;
    /// <summary>The previous reading, as a share of usual, and when it was taken.</summary>
    private (double Time, double Share)? last;
    /// <summary>When an ordinary open eye was last seen.</summary>
    private double lastOpen = double.NegativeInfinity;
    /// <summary>When the eyes fell shut, while they are shut.</summary>
    private double? shutSince;
    /// <summary>False once it is clear that the present closure cannot be timed as a blink.</summary>
    private bool timed;

    public void Reset()
    {
        usual = null;
        last = null;
        lastOpen = double.NegativeInfinity;
        shutSince = null;
        timed = false;
    }

    /// <summary>
    /// True while an ordinary blink may be going on: the eyes fell shut
    /// quickly, a moment ago. Frames taken then say little about where the
    /// user looks. Eyes that stay shut for longer are not treated as a blink
    /// here: they may simply be looking down, and that must go on being seen.
    /// </summary>
    public bool IsBlinking(double time)
    {
        if (shutSince is not { } since || !timed) return false;
        return time - since <= OrdinaryBlink;
    }

    /// <summary>
    /// Takes one reading. Returns the blink that ended with it, if one did.
    /// A missing reading changes nothing: it neither starts nor ends anything.
    /// </summary>
    public Blink? Note(double? openness, double time)
    {
        if (openness is not { } value || !double.IsFinite(value) || value < 0) return null;
        if (last is { } earlier && time <= earlier.Time) return null;
        if (usual is not { } level || !(level > 0) || last is not { } previous
            || !(time - previous.Time <= StaleAfter))
        {
            // The first reading, or the first after a long silence.
            usual = value;
            last = (time, 1);
            lastOpen = value > 0 ? time : double.NegativeInfinity;
            shutSince = null;
            timed = false;
            return null;
        }
        var share = value / level;
        var gap = time - previous.Time;
        last = (time, share);

        if (shutSince is not { } since)
        {
            if (share < ClosedLevel)
            {
                // The eyes have fallen shut somewhere between the previous
                // reading and this one.
                var fallen = previous.Share - share;
                var part = fallen > 0
                    ? Numbers.Min(Numbers.Max((previous.Share - ClosedLevel) / fallen, 0), 1)
                    : 1;
                var moment = previous.Time + part * gap;
                shutSince = moment;
                timed = gap <= LongestUnknown && moment - lastOpen <= SlowestClosing;
            }
            else
            {
                Follow(value, gap);
                if (share >= OpenLevel) lastOpen = time;
            }
            return null;
        }

        if (gap > LongestUnknown) timed = false;
        if (share >= ReopenedLevel)
        {
            // Open again, somewhere between the previous reading and this one.
            var risen = share - previous.Share;
            var part = risen > 0
                ? Numbers.Min(Numbers.Max((ReopenedLevel - previous.Share) / risen, 0), 1)
                : 1;
            var moment = previous.Time + part * gap;
            shutSince = null;
            if (share >= OpenLevel) lastOpen = time;
            if (!timed || !(moment - since <= LongestClosure)) return null;
            return new Blink(since, moment);
        }
        if (time - since > LongestClosure)
        {
            // Not a blink. Whatever the eyes are doing, this is how they are
            // now: let "usual" come down to it. Once it has, they count as
            // open again without a blink having been seen.
            timed = false;
            Follow(value, gap, RisingTime);
        }
        return null;
    }

    /// <summary>Moves the usual openness towards a reading taken gap seconds after the one before.</summary>
    private void Follow(double value, double gap, double? within = null)
    {
        if (usual is not { } level) return;
        var memory = within ?? (value > level ? RisingTime : FallingTime);
        usual = level + (value - level) * (gap / (memory + gap));
    }
}

/// <summary>
/// Recognises the signal for scrolling: two deliberate blinks, one soon after
/// the other.
///
/// People blink some seventeen times a minute without meaning to, and now and
/// then twice in a row. A blink of its own accord is over quickly: the eyes
/// are shut for about a seventh of a second, and for more than a quarter of a
/// second only a few times in a hundred. So a deliberate blink is one in
/// which the eyes are held shut for a moment, a quarter of a second or more,
/// and the signal is two of those in a row. Two is what makes it safe: a
/// single long blink happens every minute or two, two in quick succession
/// almost never. One blink alone never does anything, however long.
///
/// The times below were chosen with ten simulated hours of ordinary blinking
/// (see the Mac app's AssistSimulationTests): a shorter "shortest blink" lets
/// ordinary pairs through several times an hour, a longer one asks the user to
/// hold their eyes shut uncomfortably long.
/// </summary>
internal sealed class DoubleBlinkDetector
{
    /// <summary>
    /// A deliberate blink keeps the eyes shut at least this long, as the
    /// camera times it (from half shut to half open again). It can be no
    /// longer than <see cref="BlinkDetector.LongestClosure"/>: beyond that the
    /// user is resting their eyes or looking down.
    /// </summary>
    public const double ShortestBlink = 0.25;
    /// <summary>The second blink must begin within this time of the end of the first.</summary>
    public const double LongestPause = 0.70;

    private readonly BlinkDetector blinks = new();
    /// <summary>A deliberate blink that may turn out to be the first of two.</summary>
    private Blink? first;

    public void Reset()
    {
        blinks.Reset();
        first = null;
    }

    public bool IsBlinking(double time) => blinks.IsBlinking(time);

    /// <summary>
    /// Takes one reading of how open the eyes are (null when unknown). True in
    /// the step in which the second of two deliberate blinks ended.
    /// </summary>
    public bool Note(double? openness, double time)
    {
        if (blinks.Note(openness, time) is not { } blink) return false;
        if (!(blink.Duration >= ShortestBlink))
        {
            // An ordinary blink in between breaks the pattern.
            first = null;
            return false;
        }
        if (first is { } earlier && blink.Start - earlier.End <= LongestPause)
        {
            // Both blinks are used up: a third one starts a new pair.
            first = null;
            return true;
        }
        first = blink;
        return false;
    }
}
