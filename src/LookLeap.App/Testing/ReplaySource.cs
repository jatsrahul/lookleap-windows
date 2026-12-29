namespace LookLeap.App;

/// <summary>One frame of footage and the label of whoever asked for it to be played.</summary>
/// <param name="Path">The picture file.</param>
/// <param name="Tag">The step of the scenario the frame belongs to, or <see cref="ReplaySource.CalibrationTag"/>.</param>
internal sealed record ReplayFrame(string Path, int Tag);

/// <summary>
/// Recorded footage in place of the camera (developer switch --replay).
///
/// Ten times a second (the footage's own rate) it reads the next frame and
/// hands it to <see cref="Deliver"/>, which leads into the same path camera
/// frames take. What is played: while a calibration is on, the stretch of
/// footage in which the person looks at the screen being calibrated;
/// otherwise the playlist set with <see cref="Play"/>. With nothing to play
/// no frame is delivered, like a camera that sends none. Everything here
/// runs on the user-interface thread.
/// </summary>
internal sealed class ReplaySource : IDisposable
{
    /// <summary>What the footage goes by wherever a camera's identifier or name is expected.</summary>
    public const string CameraId = "replay-footage";
    public const string CameraName = "Recorded footage";
    public const int CalibrationTag = -1;

    public string Folder { get; }
    public Scenario Scenario { get; }

    /// <summary>
    /// Where a frame goes. The action it is given must be called on the
    /// user-interface thread once the frame has been dealt with.
    /// </summary>
    public Action<PixelFrame, Action>? Deliver { get; set; }
    /// <summary>
    /// Asked before every frame: the number of the screen (1 = leftmost)
    /// whose calibration footage should be shown now, or null when no
    /// calibration is on.
    /// </summary>
    public Func<int?>? CalibrationScreen { get; set; }
    /// <summary>
    /// Asked while a calibration is on: other frames to show for the dot on
    /// display, or null for the screen's own footage.
    /// </summary>
    public Func<IReadOnlyList<string>?>? CalibrationStandIn { get; set; }
    /// <summary>Called just before a frame is handed on.</summary>
    public Action<ReplayFrame>? OnFrameShown { get; set; }
    /// <summary>Called once a frame has been dealt with: analysed or dropped, and its reading (if any) passed to the app.</summary>
    public Action<ReplayFrame>? OnFrameHandled { get; set; }

    /// <summary>Frames that could not be read from disk.</summary>
    public List<string> UnreadableFrames { get; } = [];

    // The timer ticks more often than frames are due and each tick asks the
    // clock, so the footage keeps its pace even when a tick comes late.
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly double _ownPeriod;
    private double _period;
    private double _nextDue;
    private bool _running;
    private IReadOnlyList<ReplayFrame> _playlist = [];
    private int _position;
    private bool _loops;
    private readonly Dictionary<int, IReadOnlyList<string>> _calibrationFrames = [];
    private int _calibrationNumber;
    private int _calibrationPosition;
    /// <summary>Frames handed on and not yet dealt with, oldest first.</summary>
    private readonly Queue<ReplayFrame> _inFlight = new();

    public ReplaySource(string folder, Scenario scenario)
    {
        Folder = folder;
        Scenario = scenario;
        _ownPeriod = _period = 1.0 / (scenario.FramesPerSecond > 0 ? scenario.FramesPerSecond : 10);
        foreach (var (number, stretch) in scenario.Calibration)
        {
            _calibrationFrames[number] = Scenario.FramePaths(stretch, folder);
        }
        _timer.Tick += (_, _) => Tick();
    }

    public bool IsRunning => _running;

    /// <summary>
    /// The label of the frame whose reading the app receives next. A cursor
    /// jump belongs to this frame, however long the analysis took.
    /// </summary>
    public int? TagInFlight => _inFlight.Count > 0 ? _inFlight.Peek().Tag : null;

    public void Start()
    {
        if (_running) return;
        _running = true;
        _nextDue = AppInfo.Now;
        _timer.Start();
    }

    public void Stop()
    {
        _running = false;
        _timer.Stop();
    }

    /// <summary>
    /// Sets what is played while no calibration is on. <paramref name="loop"/>
    /// starts again from the first frame after the last.
    /// </summary>
    public void Play(IReadOnlyList<ReplayFrame> frames, bool loop, double? framesPerSecond = null)
    {
        _period = framesPerSecond is { } rate and > 0 ? 1.0 / rate : _ownPeriod;
        _playlist = frames;
        _position = 0;
        _loops = loop;
    }

    /// <summary>
    /// Every step of the scenario, one after the other. With --replay alone
    /// this is played round and round, so the app can be tried by hand.
    /// </summary>
    public IReadOnlyList<ReplayFrame> FramesOfAllSteps()
    {
        var frames = new List<ReplayFrame>();
        for (var index = 0; index < Scenario.Steps.Count; index++)
        {
            foreach (var path in Scenario.FramePaths(Scenario.Steps[index].Stretch, Folder))
            {
                frames.Add(new ReplayFrame(path, index));
            }
        }
        return frames;
    }

    private void Tick()
    {
        if (!_running) return;
        var now = AppInfo.Now;
        if (now < _nextDue) return;
        _nextDue += _period;
        // Fallen behind (the thread was busy): carry on from here instead of racing to catch up.
        if (_nextDue < now) _nextDue = now + _period;

        ReplayFrame frame;
        if (CalibrationScreen?.Invoke() is { } number)
        {
            var standIn = CalibrationStandIn?.Invoke();
            var frames = standIn;
            if (frames is null && !_calibrationFrames.TryGetValue(number, out frames)) return;
            if (frames is null || frames.Count == 0) return;
            // Each screen's stretch starts from its beginning and then keeps
            // going round for as long as that screen's dots last.
            // A stand-in counts as footage of its own.
            if (standIn is not null) number = -number;
            if (number != _calibrationNumber)
            {
                _calibrationNumber = number;
                _calibrationPosition = 0;
            }
            frame = new ReplayFrame(frames[_calibrationPosition % frames.Count], CalibrationTag);
            _calibrationPosition++;
        }
        else if (_position < _playlist.Count)
        {
            _calibrationNumber = 0;
            frame = _playlist[_position];
            _position++;
            if (_position >= _playlist.Count && _loops) _position = 0;
        }
        else
        {
            _calibrationNumber = 0;
            return;
        }
        Show(frame);
    }

    private void Show(ReplayFrame frame)
    {
        OnFrameShown?.Invoke(frame);
        if (Deliver is not { } deliver || Pictures.Load(frame.Path) is not { } picture)
        {
            // A frame that cannot be read is skipped, and whoever is counting
            // frames is still told that it is done with.
            UnreadableFrames.Add(Path.GetFileName(frame.Path));
            OnFrameHandled?.Invoke(frame);
            return;
        }
        _inFlight.Enqueue(frame);
        deliver(picture, () =>
        {
            if (_inFlight.Count > 0) _inFlight.Dequeue();
            OnFrameHandled?.Invoke(frame);
        });
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
    }
}
