using System.Drawing.Imaging;
using LookLeap.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace LookLeap.App;

internal enum CameraFailureKind
{
    /// <summary>Windows' privacy settings (or an organisation's policy) refuse the camera.</summary>
    Blocked,
    /// <summary>Another program holds the camera for itself.</summary>
    InUse,
    /// <summary>Anything else: unplugged in the meantime, a driver fault.</summary>
    Other,
}

/// <summary>Why the camera could not be started, in words fit for the status line.</summary>
internal sealed record CameraFailure(CameraFailureKind Kind, string Description);

/// <summary>
/// Owns the camera. Frames are analysed on a background thread and only the
/// resulting numbers are handed on; no frame is kept, written or sent
/// anywhere.
///
/// The camera is opened through Windows' own capture interface, shared and
/// read-only: LookLeap never takes control of the camera, so a video call can
/// always start or carry on while it watches. The price is that the picture
/// size is whatever the camera is already set to; large frames are made
/// small before they are analysed.
///
/// All public members are for the user-interface thread.
/// </summary>
internal sealed class CameraManager : IDisposable
{
    private readonly SynchronizationContext _ui;
    private readonly FramePipeline _pipeline = new();
    private bool _disposed;

    /// <summary>
    /// Counts starts and stops. Whatever a background thread was doing for an
    /// earlier start or a camera since stopped compares its own number with
    /// this one and gives up when they differ.
    /// </summary>
    private int _generation;
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private TypedEventHandler<MediaFrameReader, MediaFrameArrivedEventArgs>? _frameHandler;
    private MediaCaptureFailedEventHandler? _failedHandler;

    /// <summary>Recorded frames are worked on one after the other, in the order they were handed in.</summary>
    private Task _replayQueue = Task.CompletedTask;

    // Only touched on the thread that works on a frame.
    private double _lastPreviewAt;

    /// <summary>Called for every analysed frame; the sample is null when no face was found.</summary>
    public Action<FaceSample?, double>? OnReading { get; set; }
    /// <summary>Called when the list of cameras changes.</summary>
    public Action? OnDevicesChanged { get; set; }
    /// <summary>Called when the running camera stops by itself; the text says what to tell the user.</summary>
    public Action<string>? OnInterrupted { get; set; }
    /// <summary>Called about five times a second with the camera picture while a preview is wanted. The receiver owns the picture.</summary>
    public Action<Bitmap>? OnPreviewFrame { get; set; }

    public CameraCatalog Catalog { get; }
    public bool IsRunning { get; private set; }
    public string? ActiveDeviceId { get; private set; }

    public CameraManager(SynchronizationContext ui)
    {
        _ui = ui;
        Catalog = new CameraCatalog(ui) { Changed = DevicesChanged };
    }

    /// <summary>Starts keeping the list of cameras up to date.</summary>
    public void WatchDevices() => Catalog.Start();

    private void DevicesChanged()
    {
        if (_disposed) return;
        // Recorded footage has no device that could be unplugged.
        if (IsRunning && _capture is not null && ActiveDeviceId is { } id && Catalog.Devices.All(d => d.Id != id))
        {
            Stop();
            OnInterrupted?.Invoke("The camera stopped. Check that it is still connected.");
        }
        OnDevicesChanged?.Invoke();
    }

    // Rate control: handed straight to the frame path.

    /// <summary>
    /// Sets how often a frame is analysed. <paramref name="urgent"/> is true
    /// while a look is being confirmed or a calibration dot is being measured.
    /// </summary>
    public void SetAnalysisInterval(double seconds, bool urgent = false) => _pipeline.SetAnalysisInterval(seconds, urgent);

    /// <summary>Lets frames in which nothing moved be answered with the last reading.</summary>
    public void SetStillFrameReuse(bool enabled) => _pipeline.SetStillFrameReuse(enabled);

    public (int Analysed, int Reused) FrameCounts => _pipeline.FrameCounts;

    /// <summary>How long one face analysis takes on this PC, in milliseconds (0 until measured).</summary>
    public double AnalysisMilliseconds => _pipeline.AnalysisMilliseconds;

    /// <summary>Switches the pictures for the live preview on or off.</summary>
    public void SetPreviewWanted(bool wanted) => _pipeline.SetTap(wanted ? PreviewTap : null);

    // Starting and stopping

    /// <summary>
    /// Opens the camera <paramref name="deviceId"/> and starts delivering
    /// readings. Returns null when it runs (or when the request was overtaken
    /// by a later start or stop), otherwise why it does not.
    /// </summary>
    public async Task<CameraFailure?> StartAsync(string deviceId)
    {
        Stop();
        var generation = _generation;
        MediaCapture? capture = null;
        MediaFrameReader? reader = null;
        try
        {
            capture = new MediaCapture();
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = deviceId,
                // Pictures only; the microphone is never opened.
                StreamingCaptureMode = StreamingCaptureMode.Video,
                // Read what the camera delivers without taking control of it.
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                // Frames in ordinary memory, where the analysis can read them.
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            });
            if (generation != _generation || _disposed)
            {
                capture.Dispose();
                return null;
            }

            var source = PickSource(capture);
            if (source is null)
            {
                capture.Dispose();
                return new CameraFailure(CameraFailureKind.Other, "The camera could not be opened: it offers no video this app can read.");
            }
            reader = await CreateReaderAsync(capture, source);
            // Only ever the newest frame; older ones are dropped by Windows, not queued.
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            TypedEventHandler<MediaFrameReader, MediaFrameArrivedEventArgs> frameHandler =
                (sender, _) => FrameArrived(sender, generation);
            reader.FrameArrived += frameHandler;
            var status = await reader.StartAsync();
            if (generation != _generation || _disposed || status != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= frameHandler;
                reader.Dispose();
                capture.Dispose();
                if (generation != _generation || _disposed) return null;
                return status == MediaFrameReaderStartStatus.DeviceNotAvailable
                    ? new CameraFailure(CameraFailureKind.InUse, "The camera is in use by another app")
                    : new CameraFailure(CameraFailureKind.Other, $"The camera's video cannot be read ({status}).");
            }

            MediaCaptureFailedEventHandler failedHandler = (_, _) => _ui.Post(_ => CameraFailed(generation), null);
            capture.Failed += failedHandler;

            _capture = capture;
            _reader = reader;
            _frameHandler = frameHandler;
            _failedHandler = failedHandler;
            _pipeline.Restart();
            IsRunning = true;
            ActiveDeviceId = deviceId;
            return null;
        }
        catch (Exception error)
        {
            try
            {
                reader?.Dispose();
                capture?.Dispose();
            }
            catch (Exception)
            {
                // Already half gone.
            }
            if (generation != _generation || _disposed) return null;
            return Describe(error);
        }
    }

    /// <summary>The camera's colour video: the recording stream when there is one, otherwise the preview stream.</summary>
    private static MediaFrameSource? PickSource(MediaCapture capture)
    {
        var colour = capture.FrameSources.Values
            .Where(source => source.Info.SourceKind == MediaFrameSourceKind.Color)
            .ToArray();
        return colour.FirstOrDefault(source => source.Info.MediaStreamType == MediaStreamType.VideoRecord)
            ?? colour.FirstOrDefault(source => source.Info.MediaStreamType == MediaStreamType.VideoPreview)
            ?? colour.FirstOrDefault();
    }

    /// <summary>
    /// A reader that delivers BGRA pictures. When the camera's picture is
    /// wider than the analysis needs, Windows is asked to scale it down on the
    /// way; if it will not, the app scales the frames itself.
    /// </summary>
    private static async Task<MediaFrameReader> CreateReaderAsync(MediaCapture capture, MediaFrameSource source)
    {
        var format = source.CurrentFormat?.VideoFormat;
        if (format is not null && format.Width > FrameScaler.MaxWidth && format.Height > 0)
        {
            var (width, height) = FrameScaler.TargetSize((int)format.Width, (int)format.Height);
            try
            {
                return await capture.CreateFrameReaderAsync(
                    source, MediaEncodingSubtypes.Bgra8, new BitmapSize { Width = (uint)width, Height = (uint)height });
            }
            catch (Exception)
            {
                // Full-size frames, then.
            }
        }
        return await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
    }

    private static CameraFailure Describe(Exception error)
    {
        const int accessDenied = unchecked((int)0x80070005);
        // Windows' way of saying "another program has the camera to itself".
        const int sharingViolation = unchecked((int)0x80070020);
        const int deviceBusy = unchecked((int)0xC00D3704);
        const int devicePreempted = unchecked((int)0xC00D3EA3);

        if (error is UnauthorizedAccessException || error.HResult == accessDenied)
        {
            return new CameraFailure(CameraFailureKind.Blocked, "Needs permission to use the camera");
        }
        if (error.HResult is sharingViolation or deviceBusy or devicePreempted)
        {
            return new CameraFailure(CameraFailureKind.InUse, "The camera is in use by another app");
        }
        var reason = error.Message.ReplaceLineEndings(" ").Trim();
        return new CameraFailure(CameraFailureKind.Other, "The camera could not be opened: " + reason);
    }

    private void CameraFailed(int generation)
    {
        if (generation != _generation || !IsRunning) return;
        Stop();
        OnInterrupted?.Invoke("The camera stopped. Check that it is still connected.");
    }

    /// <summary>Stops the camera (or the footage) and lets go of it. Safe to call at any time.</summary>
    public void Stop()
    {
        _generation++;
        IsRunning = false;
        ActiveDeviceId = null;
        var reader = _reader;
        var capture = _capture;
        var frameHandler = _frameHandler;
        var failedHandler = _failedHandler;
        _reader = null;
        _capture = null;
        _frameHandler = null;
        _failedHandler = null;
        if (reader is not null || capture is not null)
        {
            _ = CloseAsync(reader, capture, frameHandler, failedHandler);
        }
    }

    /// <summary>Stops the reader and releases the camera, off the user-interface thread.</summary>
    private static async Task CloseAsync(
        MediaFrameReader? reader, MediaCapture? capture,
        TypedEventHandler<MediaFrameReader, MediaFrameArrivedEventArgs>? frameHandler,
        MediaCaptureFailedEventHandler? failedHandler)
    {
        try
        {
            if (capture is not null && failedHandler is not null) capture.Failed -= failedHandler;
            if (reader is not null)
            {
                if (frameHandler is not null) reader.FrameArrived -= frameHandler;
                await reader.StopAsync().AsTask().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // The camera may already be gone (unplugged); it is released below all the same.
        }
        try
        {
            reader?.Dispose();
            capture?.Dispose();
        }
        catch (Exception)
        {
            // Nothing more can be done with it.
        }
    }

    // Frames

    /// <summary>Runs on one of Windows' own threads each time the camera has a new frame.</summary>
    private void FrameArrived(MediaFrameReader reader, int generation)
    {
        if (generation != Volatile.Read(ref _generation)) return;
        // Asked first, so that a frame nobody wants is not even fetched.
        if (!_pipeline.IsDue(Clock.Now)) return;
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            using var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (bitmap is null) return;
            FrameAccess.Read(bitmap, (bgra, width, height, stride) => Deliver(bgra, width, height, stride, generation));
        }
        catch (Exception error)
        {
            ReportBrokenAnalysis(error, generation);
        }
    }

    /// <summary>
    /// The one path every frame takes, camera or footage: through the frame
    /// path, and the reading on to the user-interface thread.
    /// </summary>
    private void Deliver(ReadOnlySpan<byte> bgra, int width, int height, int stride, int generation)
    {
        if (_pipeline.Process(bgra, width, height, stride, out var sample, out var time) != FrameOutcome.Handled) return;
        _ui.Post(_ =>
        {
            if (generation == _generation && IsRunning) OnReading?.Invoke(sample, time);
        }, null);
    }

    private void ReportBrokenAnalysis(Exception error, int generation)
    {
        var reason = error.Message.ReplaceLineEndings(" ").Trim();
        _ui.Post(_ =>
        {
            if (generation != _generation || !IsRunning) return;
            Stop();
            OnInterrupted?.Invoke("The camera picture could not be analysed: " + reason);
        }, null);
    }

    /// <summary>
    /// Copies the frame that was just looked at into a picture for the live
    /// preview, at most five times a second. Runs on the frame's thread.
    /// </summary>
    private unsafe void PreviewTap(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        var now = Clock.Now;
        if (now - _lastPreviewAt < 0.19 || width <= 0 || height <= 0) return;
        _lastPreviewAt = now;
        var picture = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        try
        {
            var data = picture.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                for (var y = 0; y < height; y++)
                {
                    bgra.Slice(y * stride, width * 4)
                        .CopyTo(new Span<byte>((byte*)data.Scan0 + (long)y * data.Stride, width * 4));
                }
            }
            finally
            {
                picture.UnlockBits(data);
            }
        }
        catch (Exception)
        {
            picture.Dispose();
            return;
        }
        _ui.Post(_ =>
        {
            if (!_disposed && OnPreviewFrame is { } show) show(picture);
            else picture.Dispose();
        }, null);
    }

    // Recorded footage (developer switch --replay)

    /// <summary>
    /// Starts delivering readings without opening a camera: the frames come
    /// from <see cref="SubmitReplayFrame"/> instead. Everything after the
    /// frame's arrival is the same as for a camera. <paramref name="deviceId"/>
    /// is the name the footage goes by wherever a camera's identifier is expected.
    /// </summary>
    public void StartReplay(string deviceId)
    {
        Stop();
        _pipeline.Restart();
        IsRunning = true;
        ActiveDeviceId = deviceId;
    }

    /// <summary>
    /// Hands one recorded frame to the same path camera frames take.
    /// <paramref name="done"/> is called on the user-interface thread once the
    /// frame has been dealt with: after its reading (if the rate limit let it
    /// through) has been delivered.
    /// </summary>
    public void SubmitReplayFrame(byte[] bgra, int width, int height, int stride, Action done)
    {
        var generation = _generation;
        _replayQueue = _replayQueue.ContinueWith(_ =>
        {
            try
            {
                if (generation == Volatile.Read(ref _generation)) Deliver(bgra, width, height, stride, generation);
            }
            catch (Exception error)
            {
                ReportBrokenAnalysis(error, generation);
            }
            // Queued behind the reading, which Deliver put in the queue first.
            _ui.Post(_ => done(), null);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        Catalog.Dispose();
        // Waits for a frame that is being analysed, then releases the networks.
        _pipeline.Dispose();
    }
}
