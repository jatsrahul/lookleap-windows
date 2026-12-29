using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// The control panel that opens above the tray when the eye is clicked: a
/// coloured header that shows the state at a glance, cards for calibration,
/// camera, speed, edge behaviour, options, the eye features and permissions, and a footer with
/// the running totals, the version and the update and exit buttons.
///
/// The panel draws a <see cref="PanelState"/> and nothing else. Every
/// control acts at once by calling the coordinator; the coordinator then
/// hands the panel a fresh state, so what is shown always follows what is
/// true. No settings logic lives here. Layout, wording and colours are those
/// of the shared Mac and Windows design; measures are the design's at 100%
/// scaling and are multiplied up for the display the panel opens on.
/// </summary>
internal sealed class PanelForm : ScaledForm
{
    private const int DesignWidth = 360;
    private const int HeaderHeight = 92;

    /// <summary>A setting with its name on the left and its switch on the right.</summary>
    private sealed record SwitchRow(TextLabel Label, ToggleSwitch Toggle);

    private readonly AppCoordinator _app;
    /// <summary>Opened by a developer switch: stays open when another window takes the focus.</summary>
    private readonly bool _pinned;
    private readonly Rectangle _workArea;
    private readonly bool _anchorTop;
    private readonly bool _anchorLeft;
    private PanelState _state = new();
    private bool _moreOptions;
    private bool _filling;
    private bool _closing;

    private readonly HeaderView _header = new();
    private readonly Panel _scroll = new() { AutoScroll = true };
    private readonly Panel _content = new();
    private readonly Panel _footer = new();
    private readonly ToolTip _tips = new();

    private readonly CardPanel _calibrationCard = new();
    private readonly StatusDot _calibrationDot = new();
    private readonly TextLabel _calibrationText = new();
    private readonly PanelButton _calibrateButton = new();

    private readonly CardPanel _cameraCard = new();
    private readonly TextLabel _cameraTitle = new() { Text = "Camera", SingleLine = true };
    private readonly PanelButton _previewButton = new() { Text = "Live Preview" };
    private readonly QuietComboBox _cameraList = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly CardPanel _speedCard = new();
    private readonly TextLabel _speedTitle = new() { Text = "Speed", SingleLine = true };
    private readonly SegmentedControl _speed = new();
    private readonly TextLabel _speedCaption = new();

    private readonly CardPanel _edgeCard = new();
    private readonly TextLabel _edgeTitle = new() { Text = "Near the screen edge", SingleLine = true };
    private readonly SegmentedControl _edge = new();
    private readonly TextLabel _edgeCaption = new() { Text = PanelText.EdgeCaption };

    private readonly CardPanel _optionsCard = new();
    private readonly TextLabel _landingTitle = new() { Text = PanelText.LandingLabel, SingleLine = true };
    private readonly SegmentedControl _landing = new();
    private readonly TextLabel _landingCaption = new();
    private readonly SwitchRow _ringRow;
    private readonly SwitchRow _awayRow;
    private readonly DisclosureRow _more = new() { Text = "More options" };
    private readonly SwitchRow _batteryRow;
    private readonly SwitchRow _startupRow;
    private readonly SwitchRow _hotkeyRow;
    private readonly SwitchRow _learnRow;
    private readonly SwitchRow _updatesRow;

    private readonly CardPanel _eyesCard = new();
    private readonly TextLabel _eyesTitle = new() { Text = PanelText.EyesTitle, SingleLine = true };
    private readonly PanelButton _allEyesButton = new() { Text = PanelText.AllEyesButton };
    private readonly TextLabel _heldBack = new() { Text = PanelText.HeldBackLine };
    private readonly PanelButton _heldBackButton = new() { Text = PanelText.CalibrateButton };
    private readonly SwitchRow _followRow;
    private readonly SwitchRow _warpRow;
    private readonly SwitchRow _scrollRow;
    private readonly SwitchRow _sendRow;
    private readonly SwitchRow _focusRow;
    private readonly TextLabel _followCaption = new() { Text = PanelText.FollowInsideCaption };
    private readonly TextLabel _warpCaption = new() { Text = PanelText.WarpOnTouchCaption };
    private readonly TextLabel _scrollCaption = new();
    private readonly TextLabel _sendCaption = new();
    private readonly TextLabel _focusCaption = new() { Text = PanelText.FocusWindowCaption };

    private readonly CardPanel _permissionsCard = new();
    private readonly TextLabel _permissionsTitle = new() { Text = "Permissions", SingleLine = true };
    private readonly StatusDot _cameraDot = new();
    private readonly TextLabel _cameraName = new() { Text = "Camera", SingleLine = true };
    private readonly TextLabel _cameraState = new() { SingleLine = true, AlignRight = true };
    private readonly PanelButton _cameraSettings = new() { Text = "Open Camera Settings", Look = ButtonLook.Link };

    private readonly TextLabel _stats = new() { SingleLine = true };
    private readonly TextLabel _version = new() { SingleLine = true };
    private readonly TextLabel _updateLine = new();
    private readonly PanelButton _updateButton = new();
    private readonly PanelButton _exitButton = new() { Text = "Exit" };

    /// <param name="workArea">The part of the taskbar's display that is free of the taskbar.</param>
    /// <param name="anchorTop">True when the taskbar is at the top: the panel then hangs from the top edge.</param>
    /// <param name="anchorLeft">True when the taskbar is at the left: the panel then sits at the left edge.</param>
    public PanelForm(AppCoordinator app, Rectangle workArea, bool anchorTop, bool anchorLeft, bool pinned)
        : base(new Point(workArea.Left + workArea.Width / 2, workArea.Top + workArea.Height / 2))
    {
        _app = app;
        _pinned = pinned;
        _workArea = workArea;
        _anchorTop = anchorTop;
        _anchorLeft = anchorLeft;

        Text = AppInfo.Name;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;

        _followRow = NewRow(PanelText.FollowInsideTitle,
            on => _app.UpdateSettings(s => s with { FollowInside = on }));
        _warpRow = NewRow(PanelText.WarpOnTouchTitle,
            on => _app.UpdateSettings(s => s with { WarpOnTouch = on }));
        _scrollRow = NewRow(PanelText.BlinkScrollTitle,
            on => _app.UpdateSettings(s => s with { BlinkScroll = on }));
        _sendRow = NewRow(PanelText.SendWindowTitle,
            on => _app.UpdateSettings(s => s with { SendWindowHotkey = on }));
        _focusRow = NewRow(PanelText.FocusWindowTitle,
            on => _app.UpdateSettings(s => s with { FocusWindowAfterJump = on }));
        _ringRow = NewRow("Show a ring where the cursor lands",
            on => _app.UpdateSettings(s => s with { ShowJumpHighlight = on }));
        _awayRow = NewRow("Ignore looks away from the screens",
            on => _app.UpdateSettings(s => s with { IgnoreLookingAway = on }));
        _batteryRow = NewRow("Keep the camera off on battery",
            on => _app.UpdateSettings(s => s with { PauseOnBattery = on }));
        _startupRow = NewRow("Start when I sign in", on => _app.SetStartAtSignIn(on));
        _hotkeyRow = NewRow($"Shortcut {PanelText.ShortcutName} turns it on and off",
            on => _app.UpdateSettings(s => s with { HotkeyEnabled = on }));
        _learnRow = NewRow("Learn from how I use the mouse",
            on => _app.UpdateSettings(s => s with { LearnFromMouse = on }));
        _updatesRow = NewRow("Check for updates automatically",
            on => _app.UpdateSettings(s => s with { CheckForUpdates = on }));

        Build();
        Wire();
        ApplyColours();
    }

    /// <summary>The panel is a tool window with a soft shadow: it has no button on the taskbar and is not listed by Alt+Tab.</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW;
            parameters.ClassStyle |= NativeMethods.CS_DROPSHADOW;
            return parameters;
        }
    }

    private SwitchRow NewRow(string title, Action<bool> act)
    {
        var row = new SwitchRow(new TextLabel { Text = title }, new ToggleSwitch { AccessibleName = title });
        row.Toggle.Toggled += on =>
        {
            if (!_filling) act(on);
        };
        return row;
    }

    /// <summary>The choices of the two segmented controls, in the order they are shown.</summary>
    private static readonly Responsiveness[] Speeds = Enum.GetValues<Responsiveness>();
    private static readonly Sensitivity[] Edges = Enum.GetValues<Sensitivity>();
    private static readonly JumpTarget[] Landings = [JumpTarget.LastPosition, JumpTarget.Center, JumpTarget.Gaze];

    private IEnumerable<SwitchRow> MainRows => [_ringRow, _awayRow];
    private IEnumerable<(SwitchRow Row, TextLabel Caption)> EyeRows =>
    [
        (_followRow, _followCaption), (_warpRow, _warpCaption), (_scrollRow, _scrollCaption),
        (_sendRow, _sendCaption), (_focusRow, _focusCaption),
    ];
    private IEnumerable<SwitchRow> MoreRows => [_batteryRow, _startupRow, _hotkeyRow, _learnRow, _updatesRow];

    // Putting the pieces together

    private void Build()
    {
        _speed.Items = Speeds.Select(PanelText.TitleOf).ToArray();
        _speed.AccessibleName = "Speed";
        _edge.Items = Edges.Select(value => value.Title()).ToArray();
        _edge.AccessibleName = "Near the screen edge";
        _cameraList.AccessibleName = "Camera";
        _landing.Items = Landings.Select(PanelText.TitleOf).ToArray();
        _landing.AccessibleName = PanelText.LandingLabel;

        _calibrationCard.Controls.AddRange([_calibrationDot, _calibrationText, _calibrateButton]);
        _cameraCard.Controls.AddRange([_cameraTitle, _previewButton, _cameraList]);
        _speedCard.Controls.AddRange([_speedTitle, _speed, _speedCaption]);
        _edgeCard.Controls.AddRange([_edgeTitle, _edge, _edgeCaption]);
        _optionsCard.Controls.AddRange([_landingTitle, _landing, _landingCaption]);
        foreach (var row in MainRows) _optionsCard.Controls.AddRange([row.Label, row.Toggle]);
        _optionsCard.Controls.Add(_more);
        foreach (var row in MoreRows) _optionsCard.Controls.AddRange([row.Label, row.Toggle]);
        _eyesCard.Controls.AddRange([_eyesTitle, _allEyesButton, _heldBack, _heldBackButton]);
        foreach (var (row, caption) in EyeRows) _eyesCard.Controls.AddRange([row.Label, row.Toggle, caption]);
        _permissionsCard.Controls.AddRange([_permissionsTitle, _cameraDot, _cameraName, _cameraState, _cameraSettings]);

        _content.Controls.AddRange(
            [_calibrationCard, _cameraCard, _speedCard, _edgeCard, _optionsCard, _eyesCard, _permissionsCard]);
        _scroll.Controls.Add(_content);
        _footer.Controls.AddRange([_stats, _version, _updateLine, _updateButton, _exitButton]);
        // A thin line between the cards and the footer.
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Colours.Hairline);
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };
        Controls.AddRange([_header, _scroll, _footer]);
    }

    private void Wire()
    {
        _header.Toggled += on => _app.SetEnabled(on);
        _calibrateButton.Click += (_, _) => _app.StartCalibration();
        _heldBackButton.Click += (_, _) => _app.StartCalibration();
        _allEyesButton.Click += (_, _) => _app.TurnOnAllEyeFeatures();
        _landing.Picked += index => _app.UpdateSettings(s => s with { JumpTarget = Landings[index] });
        _previewButton.Click += (_, _) => _app.ShowPreview();
        _cameraList.SelectionChangeCommitted += (_, _) =>
        {
            if (_filling || _cameraList.SelectedIndex < 0) return;
            // The first entry is "System Default"; the others are cameras in the order of the state.
            var index = _cameraList.SelectedIndex;
            var id = index == 0 ? null : _state.Cameras[index - 1].Id;
            _app.UpdateSettings(s => s with { CameraID = id });
        };
        _speed.Picked += index => _app.UpdateSettings(s => s with { Responsiveness = Speeds[index] });
        _edge.Picked += index => _app.UpdateSettings(s => s with { Sensitivity = Edges[index] });
        _more.Toggled += open =>
        {
            _moreOptions = open;
            _more.Expanded = open;
            ApplyLayout();
        };
        _cameraSettings.Click += (_, _) => _app.OpenCameraSettings();
        _updateButton.Click += (_, _) =>
        {
            if (_state.Update is { } release) _app.ConfirmAndInstall(release);
            else _app.CheckForUpdatesNow();
        };
        _exitButton.Click += (_, _) => _app.Quit();
    }

    private void ApplyColours()
    {
        BackColor = Colours.Window;
        _scroll.BackColor = Colours.Window;
        _content.BackColor = Colours.Window;
        _footer.BackColor = Colours.Window;
        _header.Palette = Colours;
        foreach (var card in new[] { _calibrationCard, _cameraCard, _speedCard, _edgeCard, _optionsCard, _eyesCard, _permissionsCard })
        {
            card.Palette = Colours;
            card.Surround = Colours.Window;
            card.BackColor = Colours.Card;
            foreach (Control child in card.Controls)
            {
                // Everything on a card is drawn on the card's own colour.
                if (child is not ComboBox) child.BackColor = Colours.Card;
                switch (child)
                {
                    case ToggleSwitch toggle: toggle.Palette = Colours; break;
                    case SegmentedControl segmented: segmented.Palette = Colours; break;
                    case PanelButton button: button.Palette = Colours; break;
                    case DisclosureRow disclosure: disclosure.Palette = Colours; break;
                    case TextLabel label: label.Colour = Colours.Text; break;
                }
            }
        }
        foreach (var title in new[] { _cameraTitle, _speedTitle, _edgeTitle, _permissionsTitle, _speedCaption, _edgeCaption, _cameraState,
                     _eyesTitle, _landingCaption, _followCaption, _warpCaption, _scrollCaption, _sendCaption, _focusCaption })
        {
            title.Colour = Colours.SecondaryText;
        }
        _heldBack.Colour = Palette.Amber;
        foreach (var label in new[] { _stats, _version, _updateLine }) label.Colour = Colours.SecondaryText;
        foreach (Control child in _footer.Controls) child.BackColor = Colours.Window;
        _updateButton.Palette = Colours;
        _exitButton.Palette = Colours;
        if (Colours.IsDark)
        {
            // The standard list follows the dark colours as far as Windows lets it.
            _cameraList.FlatStyle = FlatStyle.Flat;
            _cameraList.BackColor = Colours.Control;
            _cameraList.ForeColor = Colours.Text;
        }
    }

    // Showing a state

    /// <summary>Shows <paramref name="state"/>. Cheap when nothing has changed.</summary>
    public void Display(PanelState state, bool first = false)
    {
        if (!first && state == _state) return;
        _state = state;
        _filling = true;
        try
        {
            _header.Display(state.Mood, state.StatusLine, state.Enabled);

            _calibrationDot.Colour = Palette.Dot(state.CalibrationLevel);
            _calibrationText.Text = state.CalibrationText;
            _calibrateButton.Text = state.Calibrated ? "Recalibrate…" : "Calibrate…";
            _calibrateButton.Look = state.Calibrated ? ButtonLook.Plain : ButtonLook.Prominent;
            _calibrateButton.Invalidate();

            FillCameras(state);

            _speed.SelectedIndex = IndexOf(Speeds, state.Responsiveness);
            _speedCaption.Text = state.SpeedCaption;
            _edge.SelectedIndex = IndexOf(Edges, state.Sensitivity);

            _landing.SelectedIndex = IndexOf(Landings, state.Landing);
            _landingCaption.Text = state.LandingCaption;
            Set(_followRow, state.FollowInside, first);
            Set(_warpRow, state.WarpOnTouch, first);
            Set(_scrollRow, state.BlinkScroll, first);
            Set(_sendRow, state.SendWindow, first);
            Set(_focusRow, state.FocusWindow, first);
            _scrollCaption.Text = state.ScrollCaption;
            _sendCaption.Text = state.SendWindowCaption;
            Set(_ringRow, state.ShowRing, first);
            Set(_awayRow, state.IgnoreLookingAway, first);
            Set(_batteryRow, state.PauseOnBattery, first);
            Set(_startupRow, state.StartAtSignIn, first);
            Set(_hotkeyRow, state.Hotkey, first);
            Set(_learnRow, state.LearnFromMouse, first);
            Set(_updatesRow, state.CheckForUpdates, first);

            _cameraDot.Colour = state.CameraPermission == PermissionState.Granted ? Palette.Green : Palette.Red;
            _cameraState.Text = state.CameraPermission switch
            {
                PermissionState.Granted => "Allowed",
                PermissionState.Restricted => "Blocked by your organisation",
                _ => "Blocked in Windows settings",
            };

            _stats.Text = state.StatsLine;
            _version.Text = state.VersionLine;
            _updateLine.Text = state.UpdateLine;
            _tips.SetToolTip(_updateLine, state.UpdateLine);
            if (state.Update is { } release)
            {
                _updateButton.Text = $"Update to {release.Version.Major}.{release.Version.Minor}.{release.Version.Patch}";
                _updateButton.Look = ButtonLook.Prominent;
                _updateButton.Enabled = !state.UpdateBusy;
            }
            else
            {
                _updateButton.Text = "Check for Updates";
                _updateButton.Look = ButtonLook.Plain;
                _updateButton.Enabled = !state.UpdateBusy;
            }
            _updateButton.Invalidate();
        }
        finally
        {
            _filling = false;
        }
        ApplyLayout();
    }

    private static int IndexOf<T>(IReadOnlyList<T> all, T value) where T : struct, Enum
    {
        for (var index = 0; index < all.Count; index++)
        {
            if (EqualityComparer<T>.Default.Equals(all[index], value)) return index;
        }
        return -1;
    }

    private static void Set(SwitchRow row, bool on, bool first)
    {
        if (first) row.Toggle.SetWithoutSliding(on);
        else row.Toggle.Checked = on;
    }

    private void FillCameras(PanelState state)
    {
        var titles = new List<string> { "System Default" };
        titles.AddRange(state.Cameras.Select(camera => camera.Title));
        var same = _cameraList.Items.Count == titles.Count
            && titles.Select((title, index) => Equals(_cameraList.Items[index], title)).All(equal => equal);
        if (!same)
        {
            _cameraList.BeginUpdate();
            _cameraList.Items.Clear();
            _cameraList.Items.AddRange(titles.Cast<object>().ToArray());
            _cameraList.EndUpdate();
        }
        var selected = 0;
        for (var index = 0; index < state.Cameras.Count; index++)
        {
            if (state.Cameras[index].Id == state.CameraChoice) selected = index + 1;
        }
        // An open list is left alone: the user is choosing.
        if (!_cameraList.DroppedDown && _cameraList.SelectedIndex != selected) _cameraList.SelectedIndex = selected;
    }

    // Layout

    protected override Size LayoutForScale()
    {
        var s = Metrics;
        var width = s.Px(DesignWidth);
        var headerHeight = s.Px(HeaderHeight);
        AssignFonts();

        _header.Metrics = s;
        _header.Bounds = new Rectangle(0, 0, width, headerHeight);

        var footerHeight = LayoutFooter(width);
        var margin = s.Px(12);
        var most = Math.Max(_workArea.Height - 2 * margin, headerHeight + footerHeight + s.Px(120));

        // First as wide as the panel. If the cards do not fit the display,
        // they scroll, and are laid out once more beside the scroll bar.
        var contentHeight = LayoutCards(width);
        var bodyHeight = contentHeight;
        if (headerHeight + contentHeight + footerHeight > most)
        {
            bodyHeight = most - headerHeight - footerHeight;
            contentHeight = LayoutCards(width - SystemInformation.VerticalScrollBarWidth);
            _content.Size = new Size(width - SystemInformation.VerticalScrollBarWidth, contentHeight);
        }
        else
        {
            _content.Size = new Size(width, contentHeight);
        }
        _scroll.Bounds = new Rectangle(0, headerHeight, width, bodyHeight);
        _footer.Bounds = new Rectangle(0, headerHeight + bodyHeight, width, footerHeight);

        var size = new Size(width, headerHeight + bodyHeight + footerHeight);
        Place(size, margin);
        return size;
    }

    /// <summary>Keeps the panel against the corner of the display where the tray is, whatever its height.</summary>
    private void Place(Size size, int margin)
    {
        var x = _anchorLeft ? _workArea.Left + margin : _workArea.Right - margin - size.Width;
        var y = _anchorTop ? _workArea.Top + margin : _workArea.Bottom - margin - size.Height;
        Location = new Point(x, Math.Max(y, _workArea.Top));
        RoundCorners(size);
    }

    /// <summary>
    /// Rounded corners: Windows 11 does it for the window (smooth, with a
    /// shadow); on Windows 10 the window is cut to a rounded shape instead.
    /// </summary>
    private void RoundCorners(Size size)
    {
        if (Environment.OSVersion.Version.Build >= 22000)
        {
            if (!IsHandleCreated) return;
            var preference = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(
                Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
            return;
        }
        using var outline = Painter.RoundedRectangle(new RectangleF(0, 0, size.Width, size.Height), Metrics.F(10));
        var old = Region;
        Region = new Region(outline);
        old?.Dispose();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RoundCorners(Size);
        if (Colours.IsDark)
        {
            try
            {
                // Windows' own dark look for the scroll bar beside the cards.
                NativeMethods.SetWindowTheme(_scroll.Handle, "DarkMode_Explorer", null);
            }
            catch (Exception)
            {
                // A light scroll bar on a dark panel, then.
            }
        }
    }

    private void AssignFonts()
    {
        var f = Fonts;
        _header.TitleFont = f.Title;
        _header.StatusFont = f.Caption;
        _calibrationText.Font = f.Body;
        _calibrateButton.Font = f.Body;
        _cameraTitle.Font = f.CardTitle;
        _previewButton.Font = f.Caption;
        _cameraList.Font = f.Body;
        _speedTitle.Font = f.CardTitle;
        _speed.Font = f.Caption;
        _speed.SelectedFont = f.CardTitle;
        _speedCaption.Font = f.Caption;
        _edgeTitle.Font = f.CardTitle;
        _edge.Font = f.Caption;
        _edge.SelectedFont = f.CardTitle;
        _edgeCaption.Font = f.Caption;
        foreach (var row in MainRows.Concat(MoreRows)) row.Label.Font = f.Body;
        _more.Font = f.Body;
        _permissionsTitle.Font = f.CardTitle;
        _cameraName.Font = f.Body;
        _landingTitle.Font = f.Body;
        _landing.Font = f.Caption;
        _landing.SelectedFont = f.CardTitle;
        _landingCaption.Font = f.Caption;
        _eyesTitle.Font = f.CardTitle;
        _allEyesButton.Font = f.Caption;
        _heldBack.Font = f.CardTitle;
        _heldBackButton.Font = f.Caption;
        foreach (var (row, caption) in EyeRows)
        {
            row.Label.Font = f.Body;
            caption.Font = f.Caption;
        }
        _cameraState.Font = f.Caption;
        _cameraSettings.Font = f.Caption;
        _stats.Font = f.Caption;
        _version.Font = f.Caption;
        _updateLine.Font = f.Caption;
        _updateButton.Font = f.Body;
        _exitButton.Font = f.Body;
    }

    /// <summary>Places the cards one under the other for a body of the given width; returns the height they need.</summary>
    private int LayoutCards(int width)
    {
        var s = Metrics;
        int pad = s.Px(14), gap = s.Px(10), inner = s.Px(12), small = s.Px(8);
        var cardWidth = width - 2 * pad;
        var innerWidth = cardWidth - 2 * inner;
        var lineHeight = Painter.WrappedHeight("Ag", Fonts.Body, innerWidth);
        var captionHeight = Painter.WrappedHeight("Ag", Fonts.Caption, innerWidth);
        var titleHeight = Painter.WrappedHeight("Ag", Fonts.CardTitle, innerWidth);
        var y = pad;

        // a. Calibration: dot, text, button.
        {
            var buttonHeight = s.Px(28);
            var buttonWidth = _calibrateButton.FittingWidth(s.Px(12));
            var dot = s.Px(9);
            var textLeft = inner + dot + small;
            var textWidth = innerWidth - dot - small - small - buttonWidth;
            var textHeight = Math.Max(Painter.WrappedHeight(_calibrationText.Text, Fonts.Body, textWidth), lineHeight);
            var rowHeight = Math.Max(buttonHeight, textHeight);
            _calibrationDot.Bounds = new Rectangle(inner, inner + (rowHeight - dot) / 2, dot, dot);
            _calibrationText.Bounds = new Rectangle(textLeft, inner + (rowHeight - textHeight) / 2, textWidth, textHeight);
            _calibrateButton.Bounds = new Rectangle(
                inner + innerWidth - buttonWidth, inner + (rowHeight - buttonHeight) / 2, buttonWidth, buttonHeight);
            y = PlaceCard(_calibrationCard, pad, y, cardWidth, rowHeight + 2 * inner) + gap;
        }

        // b. Camera: title and "Live Preview" on one line, the list on a line of its own (names can be long).
        {
            var buttonHeight = s.Px(24);
            var buttonWidth = _previewButton.FittingWidth(s.Px(10));
            _cameraTitle.Bounds = new Rectangle(inner, inner, innerWidth - buttonWidth - small, buttonHeight);
            _previewButton.Bounds = new Rectangle(inner + innerWidth - buttonWidth, inner, buttonWidth, buttonHeight);
            _cameraList.Bounds = new Rectangle(inner, inner + buttonHeight + small, innerWidth, _cameraList.Height);
            y = PlaceCard(_cameraCard, pad, y, cardWidth, inner + buttonHeight + small + _cameraList.Height + inner) + gap;
        }

        // c. Speed and d. Edge: title, choices, caption.
        y = LayoutChoiceCard(_speedCard, _speedTitle, _speed, _speedCaption, pad, y, cardWidth, titleHeight) + gap;
        y = LayoutChoiceCard(_edgeCard, _edgeTitle, _edge, _edgeCaption, pad, y, cardWidth, titleHeight) + gap;

        // e. Options: where the cursor lands, two switches, then "More options" with five more.
        {
            var rowY = inner;
            _landingTitle.Bounds = new Rectangle(inner, rowY, innerWidth, lineHeight);
            _landing.CornerRadius = s.F(7);
            _landing.Bounds = new Rectangle(inner, _landingTitle.Bottom + s.Px(6), innerWidth, s.Px(30));
            _landingCaption.Bounds = new Rectangle(
                inner, _landing.Bottom + s.Px(6), innerWidth,
                Painter.WrappedHeight(_landingCaption.Text, Fonts.Caption, innerWidth));
            rowY = _landingCaption.Bottom + s.Px(10);
            foreach (var row in MainRows) rowY = LayoutRow(row, rowY, inner, innerWidth, lineHeight, visible: true) + s.Px(10);
            _more.Bounds = new Rectangle(inner, rowY, innerWidth, s.Px(24));
            rowY += s.Px(24);
            foreach (var row in MoreRows)
            {
                if (_moreOptions) rowY = LayoutRow(row, rowY + s.Px(10), inner, innerWidth, lineHeight, visible: true);
                else LayoutRow(row, rowY, inner, innerWidth, lineHeight, visible: false);
            }
            y = PlaceCard(_optionsCard, pad, y, cardWidth, rowY + inner) + gap;
        }

        // f. The eye features: title and "all on", the amber line, then each switch with what it does.
        {
            var buttonHeight = s.Px(24);
            var allWidth = _allEyesButton.FittingWidth(s.Px(10));
            var allOn = _state.AllEyesOn;
            _allEyesButton.Visible = !allOn;
            _eyesTitle.Bounds = new Rectangle(inner, inner, innerWidth - (allOn ? 0 : allWidth + small), buttonHeight);
            _allEyesButton.Bounds = new Rectangle(inner + innerWidth - allWidth, inner, allWidth, buttonHeight);
            var rowY = inner + buttonHeight + small;
            _heldBack.Visible = _state.HeldBack;
            _heldBackButton.Visible = _state.HeldBack;
            if (_state.HeldBack)
            {
                var buttonWidth = _heldBackButton.FittingWidth(s.Px(10));
                var textWidth = innerWidth - buttonWidth - small;
                var height = Math.Max(Painter.WrappedHeight(_heldBack.Text, Fonts.CardTitle, textWidth), buttonHeight);
                _heldBack.Bounds = new Rectangle(inner, rowY, textWidth, height);
                _heldBackButton.Bounds = new Rectangle(
                    inner + innerWidth - buttonWidth, rowY + (height - buttonHeight) / 2, buttonWidth, buttonHeight);
                rowY += height + s.Px(10);
            }
            foreach (var (row, caption) in EyeRows)
            {
                rowY = LayoutRow(row, rowY, inner, innerWidth, lineHeight, visible: true) + s.Px(2);
                var height = Painter.WrappedHeight(caption.Text, Fonts.Caption, innerWidth);
                caption.Bounds = new Rectangle(inner, rowY, innerWidth, height);
                rowY += height + s.Px(10);
            }
            y = PlaceCard(_eyesCard, pad, y, cardWidth, rowY - s.Px(10) + inner) + gap;
        }

        // g. Permissions: on Windows only the camera, and the way to its Settings page.
        {
            var dot = s.Px(9);
            var rowHeight = Math.Max(lineHeight, s.Px(20));
            var rowY = inner + titleHeight + small;
            var nameWidth = Painter.TextWidth(_cameraName.Text, Fonts.Body) + s.Px(4);
            _permissionsTitle.Bounds = new Rectangle(inner, inner, innerWidth, titleHeight);
            _cameraDot.Bounds = new Rectangle(inner, rowY + (rowHeight - dot) / 2, dot, dot);
            _cameraName.Bounds = new Rectangle(inner + dot + small, rowY, nameWidth, rowHeight);
            var stateLeft = inner + dot + small + nameWidth + small;
            _cameraState.Bounds = new Rectangle(stateLeft, rowY, inner + innerWidth - stateLeft, rowHeight);
            var linkY = rowY + rowHeight + s.Px(6);
            var linkHeight = captionHeight + s.Px(4);
            _cameraSettings.Bounds = new Rectangle(inner, linkY, _cameraSettings.FittingWidth(0) + s.Px(2), linkHeight);
            y = PlaceCard(_permissionsCard, pad, y, cardWidth, linkY + linkHeight + inner) + gap;
        }

        return y - gap + pad;
    }

    private static int PlaceCard(CardPanel card, int x, int y, int width, int height)
    {
        card.Bounds = new Rectangle(x, y, width, height);
        return y + height;
    }

    private int LayoutChoiceCard(
        CardPanel card, TextLabel title, SegmentedControl choices, TextLabel caption, int pad, int y, int cardWidth, int titleHeight)
    {
        var s = Metrics;
        int inner = s.Px(12), small = s.Px(8);
        var innerWidth = cardWidth - 2 * inner;
        var captionHeight = Painter.WrappedHeight(caption.Text, Fonts.Caption, innerWidth);
        title.Bounds = new Rectangle(inner, inner, innerWidth, titleHeight);
        choices.CornerRadius = s.F(7);
        choices.Bounds = new Rectangle(inner, inner + titleHeight + small, innerWidth, s.Px(30));
        caption.Bounds = new Rectangle(inner, choices.Bottom + small, innerWidth, captionHeight);
        return PlaceCard(card, pad, y, cardWidth, caption.Bottom + inner);
    }

    /// <summary>Places one switch row at <paramref name="y"/>; returns where it ends.</summary>
    private int LayoutRow(SwitchRow row, int y, int inner, int innerWidth, int lineHeight, bool visible)
    {
        var s = Metrics;
        row.Label.Visible = visible;
        row.Toggle.Visible = visible;
        if (!visible) return y;
        int switchWidth = s.Px(38), switchHeight = s.Px(22);
        var labelWidth = innerWidth - switchWidth - s.Px(10);
        var labelHeight = Math.Max(Painter.WrappedHeight(row.Label.Text, Fonts.Body, labelWidth), lineHeight);
        var rowHeight = Math.Max(labelHeight, switchHeight);
        row.Label.Bounds = new Rectangle(inner, y + (rowHeight - labelHeight) / 2, labelWidth, labelHeight);
        row.Toggle.Bounds = new Rectangle(inner + innerWidth - switchWidth, y + (rowHeight - switchHeight) / 2, switchWidth, switchHeight);
        return y + rowHeight;
    }

    /// <summary>
    /// The footer: the running totals, then the version with the update state
    /// under it on the left and the two buttons on the right. Returns its height.
    /// </summary>
    private int LayoutFooter(int width)
    {
        var s = Metrics;
        int pad = s.Px(14), small = s.Px(8);
        var innerWidth = width - 2 * pad;
        var captionHeight = Painter.WrappedHeight("Ag", Fonts.Caption, innerWidth);
        var buttonHeight = s.Px(28);

        _stats.Bounds = new Rectangle(pad, pad, innerWidth, captionHeight);
        var rowY = pad + captionHeight + small;

        var exitWidth = _exitButton.FittingWidth(s.Px(14));
        var updateWidth = _updateButton.FittingWidth(s.Px(12));
        _exitButton.Bounds = new Rectangle(pad + innerWidth - exitWidth, rowY, exitWidth, buttonHeight);
        _updateButton.Bounds = new Rectangle(_exitButton.Left - small - updateWidth, rowY, updateWidth, buttonHeight);

        var textWidth = _updateButton.Left - small - pad;
        // The update state may take up to three lines; the rest is in its tooltip.
        var updateHeight = Math.Min(Painter.WrappedHeight(_updateLine.Text, Fonts.Caption, textWidth), 3 * captionHeight);
        var textHeight = captionHeight + (updateHeight > 0 ? s.Px(2) + updateHeight : 0);
        var rowHeight = Math.Max(buttonHeight, textHeight);
        var textY = rowY + (rowHeight - textHeight) / 2;
        _version.Bounds = new Rectangle(pad, textY, textWidth, captionHeight);
        _updateLine.Bounds = new Rectangle(pad, textY + captionHeight + s.Px(2), textWidth, updateHeight);
        _updateLine.Visible = updateHeight > 0;
        _exitButton.Top = rowY + (rowHeight - buttonHeight) / 2;
        _updateButton.Top = _exitButton.Top;
        return rowY + rowHeight + pad;
    }

    // Opening and closing

    /// <summary>Opens the panel showing <paramref name="state"/> and gives it the keyboard.</summary>
    public void Open(PanelState state)
    {
        Display(state, first: true);
        Show();
        TakeFocus();
        // Nothing has the focus ring until the user reaches for the keyboard.
        ActiveControl = null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Clicking anywhere else closes the panel, like any flyout of the tray.
        if (!_pinned && !_closing && Visible) BeginInvoke(Close);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        base.OnFormClosing(e);
    }

    /// <summary>The panel is a flyout: carried to a display with another scaling it simply closes.</summary>
    protected override void MovedToOtherScaling(float factor, Point suggestedLocation)
    {
        if (!_closing) BeginInvoke(Close);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    // For the automated run's pictures

    /// <summary>
    /// A picture of the whole panel at its full height with "More options"
    /// open, also where the real panel has to scroll: header, every card and
    /// the footer drawn one under the other.
    /// </summary>
    public Bitmap WholePicture()
    {
        var wasOpen = _moreOptions;
        var scrolled = _scroll.AutoScrollPosition;
        _moreOptions = true;
        _more.Expanded = true;
        ApplyLayout();
        try
        {
            var width = _header.Width;
            var picture = new Bitmap(
                width, _header.Height + _content.Height + _footer.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(picture))
            {
                g.Clear(Colours.Window);
            }
            _header.DrawToBitmap(picture, new Rectangle(0, 0, _header.Width, _header.Height));
            _content.DrawToBitmap(picture, new Rectangle(0, _header.Height, _content.Width, _content.Height));
            _footer.DrawToBitmap(picture, new Rectangle(0, _header.Height + _content.Height, _footer.Width, _footer.Height));
            return picture;
        }
        finally
        {
            _moreOptions = wasOpen;
            _more.Expanded = wasOpen;
            ApplyLayout();
            _scroll.AutoScrollPosition = new Point(-scrolled.X, -scrolled.Y);
        }
    }
}
