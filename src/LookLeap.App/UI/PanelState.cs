using System.Collections;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>One camera in the panel's drop-down.</summary>
internal sealed record PanelCamera(string Id, string Title);

/// <summary>A list that is equal to another list with the same items in the same order.</summary>
internal sealed class ValueList<T>(IEnumerable<T> items) : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    private readonly T[] _items = items.ToArray();

    public static readonly ValueList<T> Empty = new([]);

    public int Count => _items.Length;
    public T this[int index] => _items[index];
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

    public bool Equals(ValueList<T>? other) => other is not null && _items.SequenceEqual(other._items);
    public override bool Equals(object? obj) => Equals(obj as ValueList<T>);
    public override int GetHashCode() => _items.Length;
}

/// <summary>
/// Everything the control panel shows, as plain values. The coordinator
/// fills one in each time something changes; the panel only draws it. Two
/// states with the same content are equal, so the once-a-second
/// housekeeping does not redraw an open panel for nothing.
/// </summary>
internal sealed record PanelState
{
    // Header
    public Mood Mood { get; init; } = Mood.Resting;
    public string StatusLine { get; init; } = "";
    public bool Enabled { get; init; }

    // Calibration
    public bool Calibrated { get; init; }
    public string CalibrationText { get; init; } = PanelText.NotCalibrated;
    public PanelLevel CalibrationLevel { get; init; } = PanelLevel.Bad;

    // Camera. An empty choice stands for "System Default".
    public string CameraChoice { get; init; } = "";
    public ValueList<PanelCamera> Cameras { get; init; } = ValueList<PanelCamera>.Empty;

    // Speed and edge
    public Responsiveness Responsiveness { get; init; } = Responsiveness.Fast;
    public string SpeedCaption { get; init; } = "";
    public Sensitivity Sensitivity { get; init; } = Sensitivity.Normal;

    // Options
    public JumpTarget Landing { get; init; } = JumpTarget.LastPosition;
    public string LandingCaption { get; init; } = "";
    public bool ShowRing { get; init; } = true;
    public bool IgnoreLookingAway { get; init; } = true;
    public bool PauseOnBattery { get; init; }
    public bool StartAtSignIn { get; init; }
    public bool Hotkey { get; init; } = true;
    public bool LearnFromMouse { get; init; } = true;
    public bool CheckForUpdates { get; init; } = true;

    // Eyes (beta)
    /// <summary>A switch needs nine dots per screen and the calibration has fewer.</summary>
    public bool HeldBack { get; init; }
    public bool FollowInside { get; init; }
    public bool WarpOnTouch { get; init; }
    public bool BlinkScroll { get; init; }
    public string ScrollCaption { get; init; } = "";
    public bool SendWindow { get; init; }
    public string SendWindowCaption { get; init; } = "";
    public bool FocusWindow { get; init; }
    public bool AllEyesOn => Landing == JumpTarget.Gaze && FollowInside && WarpOnTouch && BlinkScroll && SendWindow && FocusWindow;

    // Permissions
    public PermissionState CameraPermission { get; init; } = PermissionState.Granted;

    // Footer
    public string StatsLine { get; init; } = PanelText.NoJumps;
    public string VersionLine { get; init; } = "";
    public string UpdateLine { get; init; } = "";
    /// <summary>The newer release, when there is one: the footer then offers "Update to x.y.z".</summary>
    public ReleaseInfo? Update { get; init; }
    public bool UpdateBusy { get; init; }
}
