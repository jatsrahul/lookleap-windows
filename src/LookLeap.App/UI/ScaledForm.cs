using System.Reflection;
using System.Runtime.InteropServices;

namespace LookLeap.App;

/// <summary>
/// The base of the app's windows. Each window lays itself out for the
/// scaling of the display it is on (100%, 150%, 200%) with its own fonts and
/// measures, instead of leaving it to Windows Forms' automatic scaling,
/// which blurs or misplaces hand-drawn parts. When a window is dragged to a
/// display with another scaling, it lays itself out afresh.
/// </summary>
internal abstract class ScaledForm : Form
{
    private static Icon? _appIcon;

    protected Scaling Metrics { get; private set; }
    protected FontSet Fonts { get; private set; }
    protected Palette Colours { get; }

    /// <param name="near">A point on the display the window will open on.</param>
    protected ScaledForm(Point near)
    {
        AutoScaleMode = AutoScaleMode.None;
        Metrics = new Scaling(DisplayProvider.ScaleAt(near));
        Fonts = new FontSet(Metrics);
        Colours = Palette.Current;
        BackColor = Colours.Window;
        ForeColor = Colours.Text;
        Font = Fonts.Body;
        if (AppIcon is { } icon) Icon = icon;
    }

    /// <summary>The app's icon, read once from inside the program.</summary>
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon is not null) return _appIcon;
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LookLeap.App.Assets.app.ico");
                if (stream is not null) _appIcon = new Icon(stream);
            }
            catch (Exception)
            {
                // Windows' default icon, then.
            }
            return _appIcon;
        }
    }

    /// <summary>
    /// Places and sizes everything for the current <see cref="Metrics"/> and
    /// <see cref="Fonts"/>, and returns the size the window's content needs.
    /// </summary>
    protected abstract Size LayoutForScale();

    /// <summary>Lays the window out and gives it the size its content needs.</summary>
    protected void ApplyLayout()
    {
        ClientSize = LayoutForScale();
    }

    /// <summary>Takes on another scaling: new measures, new fonts, and everything laid out afresh.</summary>
    private void AdoptScale(float factor)
    {
        var old = Fonts;
        Metrics = new Scaling(factor);
        Fonts = new FontSet(Metrics);
        Font = Fonts.Body;
        ApplyLayout();
        Invalidate(true);
        old.Dispose();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // The scaling was read off the display before the window existed.
        // Now that it exists, Windows itself says which scaling it has.
        uint dpi;
        try
        {
            dpi = NativeMethods.GetDpiForWindow(Handle);
        }
        catch (Exception)
        {
            dpi = 0;
        }
        if (dpi >= 48 && Math.Abs(dpi / 96f - Metrics.Factor) > 0.01f) AdoptScale(dpi / 96f);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Once more now that the window is real, in case Windows Forms resized it on the way.
        ApplyLayout();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_DPICHANGED)
        {
            // The window now sits on a display with another scaling. Windows
            // suggests where it should go; the size is worked out afresh here,
            // and Windows Forms' own rescaling is not wanted.
            var dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
            var suggested = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
            if (dpi >= 48 && Math.Abs(dpi / 96f - Metrics.Factor) > 0.01f)
            {
                MovedToOtherScaling(dpi / 96f, new Point(suggested.Left, suggested.Top));
            }
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Called when the window was moved to a display with another scaling; the default lays it out again there.</summary>
    protected virtual void MovedToOtherScaling(float factor, Point suggestedLocation)
    {
        AdoptScale(factor);
        Location = suggestedLocation;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Fonts.Dispose();
    }

    /// <summary>
    /// Brings the window to the front and gives it the keyboard. Windows
    /// allows this when the user has just clicked something of this app.
    /// </summary>
    protected void TakeFocus()
    {
        Activate();
        if (IsHandleCreated) NativeMethods.SetForegroundWindow(Handle);
    }
}
