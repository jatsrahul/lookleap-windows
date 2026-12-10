using Windows.Devices.Enumeration;

namespace LookLeap.App;

/// <summary>One camera as Windows lists it.</summary>
/// <param name="Id">Windows' own identifier of the camera; stays the same across restarts.</param>
/// <param name="Name">The name shown to the user, for example "Integrated Webcam".</param>
internal sealed record CameraDevice(string Id, string Name);

/// <summary>
/// The list of cameras, kept up to date while the app runs: Windows tells
/// the watcher whenever a camera is plugged in or pulled out.
/// </summary>
internal sealed class CameraCatalog : IDisposable
{
    private readonly object _sync = new();
    /// <summary>In the order Windows reported them; a camera plugged in later goes to the end.</summary>
    private readonly List<DeviceInformation> _devices = [];
    private readonly SynchronizationContext _ui;
    private DeviceWatcher? _watcher;

    /// <summary>Called on the user-interface thread when the list has changed.</summary>
    public Action? Changed { get; set; }

    public CameraCatalog(SynchronizationContext ui)
    {
        _ui = ui;
    }

    /// <summary>Starts watching. Windows first reports every camera that is there, then every change.</summary>
    public void Start()
    {
        if (_watcher is not null) return;
        try
        {
            var watcher = DeviceInformation.CreateWatcher(DeviceClass.VideoCapture);
            // All three have to be listened to, or Windows stops reporting changes.
            watcher.Added += OnAdded;
            watcher.Removed += OnRemoved;
            watcher.Updated += OnUpdated;
            watcher.Start();
            _watcher = watcher;
        }
        catch (Exception)
        {
            // No list, then: the panel shows "No camera found".
            _watcher = null;
        }
    }

    public void Dispose()
    {
        var watcher = _watcher;
        _watcher = null;
        if (watcher is null) return;
        try
        {
            watcher.Added -= OnAdded;
            watcher.Removed -= OnRemoved;
            watcher.Updated -= OnUpdated;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
        catch (Exception)
        {
            // The app is closing; nothing depends on the watcher any more.
        }
    }

    /// <summary>Every camera that is connected and switched on, in a stable order.</summary>
    public IReadOnlyList<CameraDevice> Devices
    {
        get
        {
            lock (_sync)
            {
                return _devices.Where(d => d.IsEnabled).Select(d => new CameraDevice(d.Id, d.Name)).ToArray();
            }
        }
    }

    /// <summary>
    /// The camera "System Default" stands for: the first one Windows lists,
    /// which is also the one Windows itself hands to a program that names none.
    /// </summary>
    public string? DefaultDeviceId => Devices.FirstOrDefault()?.Id;

    /// <summary>
    /// The camera a setting refers to: the chosen one if it is connected,
    /// otherwise the default.
    /// </summary>
    public string? Resolve(string? preferred)
    {
        var devices = Devices;
        if (preferred is not null && devices.Any(d => d.Id == preferred)) return preferred;
        return devices.FirstOrDefault()?.Id;
    }

    // These three arrive on a background thread.

    private void OnAdded(DeviceWatcher sender, DeviceInformation device)
    {
        lock (_sync)
        {
            _devices.RemoveAll(d => d.Id == device.Id);
            _devices.Add(device);
        }
        Notify();
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        lock (_sync) _devices.RemoveAll(d => d.Id == update.Id);
        Notify();
    }

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        lock (_sync)
        {
            // The same object, brought up to date (it may have been renamed or switched off).
            _devices.Find(d => d.Id == update.Id)?.Update(update);
        }
        Notify();
    }

    private void Notify()
    {
        _ui.Post(_ => Changed?.Invoke(), null);
    }

    /// <summary>
    /// The names of all cameras, asked once (for the self-test, which has no
    /// running app around it). Never waits longer than a few seconds.
    /// </summary>
    public static IReadOnlyList<string> NamesNow()
    {
        try
        {
            // On a pool thread, so that waiting here cannot block the answer's own delivery.
            var task = Task.Run(async () =>
            {
                var found = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                return found.Where(d => d.IsEnabled).Select(d => d.Name).ToArray();
            });
            return task.Wait(TimeSpan.FromSeconds(5)) ? task.Result : [];
        }
        catch (Exception)
        {
            return [];
        }
    }
}
