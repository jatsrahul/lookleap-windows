using LookLeap.Core;
using LookLeap.Vision;

namespace LookLeap.App;

/// <summary>Receives the picture that was just looked at (already scaled down), for the live preview.</summary>
internal delegate void FrameTap(ReadOnlySpan<byte> bgra, int width, int height, int stride);

/// <summary>What became of a frame handed to <see cref="FramePipeline.Process"/>.</summary>
internal enum FrameOutcome
{
    /// <summary>Too soon after the last analysis: the frame was dropped unread.</summary>
    NotDue,
    /// <summary>Another frame is still being worked on: the frame was dropped unread.</summary>
    Busy,
    /// <summary>The frame gave a reading (which may be "no face").</summary>
    Handled,
}

/// <summary>
/// The one path every frame takes, whether the camera delivered it or it was
/// read from recorded footage: the rate limit decides whether the frame is
/// looked at at all, a large frame is made small, the still-frame gate
/// decides whether it has to be analysed again, and the analyzer turns it
/// into numbers. No frame is kept, written or sent anywhere.
///
/// It has no Windows calls in it, so the test project that runs on Linux
/// drives exactly this code. Settings may be changed from any thread;
/// frames are worked on one at a time.
/// </summary>
internal sealed class FramePipeline : IDisposable
{
    private readonly Func<double> _clock;

    // Set from the user-interface thread, read by whichever thread brings a frame.
    private readonly object _settings = new();
    private double _interval = 0.1;
    private bool _urgent;
    private bool _gateEnabled;
    private double _nextAnalysis;
    /// <summary>Smoothed time one analysis takes on this PC, in seconds (0 until measured).</summary>
    private double _analysisCost;
    private int _analysed;
    private int _reused;
    private bool _restartPending;
    private FrameTap? _tap;

    // Touched only while a frame is being worked on.
    private readonly object _work = new();
    private readonly FrameGate _gate = new();
    private FaceAnalyzer? _analyzer;
    private FaceSample? _lastSample;
    private byte[] _scaled = [];
    private bool _disposed;

    public FramePipeline(Func<double>? clock = null)
    {
        _clock = clock ?? (() => Clock.Now);
    }

    /// <summary>
    /// Sets how often a frame is analysed. Frames in between are dropped
    /// unread. <paramref name="urgent"/> is true while a look is being
    /// confirmed or a calibration dot is being measured.
    /// </summary>
    public void SetAnalysisInterval(double seconds, bool urgent = false)
    {
        lock (_settings)
        {
            _interval = Math.Max(seconds, AnalysisPacing.ShortestInterval);
            _urgent = urgent;
            // A shorter interval takes effect at once.
            _nextAnalysis = Math.Min(
                _nextAnalysis, _clock() + AnalysisPacing.Spacing(_interval, _analysisCost, urgent));
        }
    }

    /// <summary>
    /// Lets frames in which nothing moved be answered with the last reading
    /// instead of a new analysis. Off during calibration and while a look is
    /// being confirmed, when every frame has to be measured afresh.
    /// </summary>
    public void SetStillFrameReuse(bool enabled)
    {
        lock (_settings) _gateEnabled = enabled;
    }

    /// <summary>Who wants to see the frames that are looked at (the live preview), or null.</summary>
    public void SetTap(FrameTap? tap)
    {
        lock (_settings) _tap = tap;
    }

    /// <summary>How many frames were analysed, and how many answered from the last analysis, since the last restart.</summary>
    public (int Analysed, int Reused) FrameCounts
    {
        get
        {
            lock (_settings) return (_analysed, _reused);
        }
    }

    /// <summary>How long one face analysis takes on this PC, in milliseconds (0 until measured).</summary>
    public double AnalysisMilliseconds
    {
        get
        {
            lock (_settings) return _analysisCost * 1000;
        }
    }

    /// <summary>A new camera, or footage, is about to deliver: forget the last picture and start counting afresh.</summary>
    public void Restart()
    {
        lock (_settings)
        {
            _nextAnalysis = 0;
            _analysed = 0;
            _reused = 0;
            _analysisCost = 0;
            _restartPending = true;
        }
    }

    /// <summary>
    /// True when a frame arriving now would be looked at. The camera asks
    /// before it reads a frame out of the driver, so that frames in between
    /// cost nothing.
    /// </summary>
    public bool IsDue(double now)
    {
        lock (_settings) return now >= _nextAnalysis;
    }

    /// <summary>
    /// Deals with one frame. When the outcome is <see cref="FrameOutcome.Handled"/>,
    /// <paramref name="sample"/> is the reading (null for "no face") and
    /// <paramref name="time"/> the moment it belongs to.
    /// </summary>
    /// <param name="bgra">4 bytes per pixel (blue, green, red, alpha), rows from top to bottom.</param>
    public FrameOutcome Process(
        ReadOnlySpan<byte> bgra, int width, int height, int stride, out FaceSample? sample, out double time)
    {
        sample = null;
        time = _clock();
        if (!Monitor.TryEnter(_work)) return FrameOutcome.Busy;
        try
        {
            if (_disposed) return FrameOutcome.NotDue;
            var now = time;
            bool mayReuse;
            bool restart;
            FrameTap? tap;
            lock (_settings)
            {
                if (now < _nextAnalysis) return FrameOutcome.NotDue;
                _nextAnalysis = now + AnalysisPacing.Spacing(_interval, _analysisCost, _urgent);
                mayReuse = _gateEnabled;
                restart = _restartPending;
                _restartPending = false;
                tap = _tap;
            }
            if (restart)
            {
                _gate.Reset();
                _lastSample = null;
                _analyzer?.Reset();
            }

            // A large picture is made small first; everything after sees the small one.
            var (scaledWidth, scaledHeight) = FrameScaler.TargetSize(width, height);
            ReadOnlySpan<byte> frame = bgra;
            var frameStride = stride;
            if (scaledWidth != width || scaledHeight != height)
            {
                var needed = scaledWidth * scaledHeight * 4;
                if (_scaled.Length != needed) _scaled = new byte[needed];
                FrameScaler.Scale(bgra, width, height, stride, _scaled, scaledWidth, scaledHeight);
                frame = _scaled;
                frameStride = scaledWidth * 4;
            }

            if (mayReuse && _gate.IsUnchanged(frame, scaledWidth, scaledHeight, frameStride, now))
            {
                // Nothing moved: the last reading still holds.
                if (_lastSample is { } last)
                {
                    sample = new FaceSample(now, last.Features, last.Quality, last.FaceCount, last.EyeOpenness);
                }
                lock (_settings) _reused++;
            }
            else
            {
                // The networks are loaded the first time a frame needs them,
                // on this thread, so that starting the app does not wait for them.
                _analyzer ??= new FaceAnalyzer();
                var measurement = _analyzer.Analyze(frame, scaledWidth, scaledHeight, frameStride);
                (float X, float Y, float Width, float Height)? box = null;
                if (measurement is { } found)
                {
                    sample = new FaceSample(now, found.Features, found.Quality, found.FaceCount, found.EyeOpenness);
                    box = (found.BoxX, found.BoxY, found.BoxWidth, found.BoxHeight);
                }
                _lastSample = sample;
                _gate.Remember(frame, scaledWidth, scaledHeight, frameStride, box, now);
                var took = _clock() - now;
                lock (_settings)
                {
                    _analysed++;
                    _analysisCost = _analysisCost == 0 ? took : 0.8 * _analysisCost + 0.2 * took;
                }
            }
            tap?.Invoke(frame, scaledWidth, scaledHeight, frameStride);
            return FrameOutcome.Handled;
        }
        finally
        {
            Monitor.Exit(_work);
        }
    }

    /// <summary>Releases the two networks. Waits for a frame that is being worked on.</summary>
    public void Dispose()
    {
        lock (_work)
        {
            if (_disposed) return;
            _disposed = true;
            _analyzer?.Dispose();
            _analyzer = null;
        }
    }
}
