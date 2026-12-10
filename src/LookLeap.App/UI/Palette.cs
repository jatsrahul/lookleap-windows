using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>What the header's colour and the eye's shape say at a glance.</summary>
internal enum Mood
{
    /// <summary>Watching, ready to jump: teal to indigo, an open eye.</summary>
    Following,
    /// <summary>Resting or switched off: slate, a crossed-out eye.</summary>
    Resting,
    /// <summary>Something needs the user: amber to rust, an eye with a warning.</summary>
    Attention,
}

/// <summary>
/// The colours of the control panel and the other windows. The brand colours
/// are those of the shared Mac and Windows design; the neutral ones follow
/// Windows' light or dark setting for apps.
/// </summary>
internal sealed class Palette
{
    // The same on both systems and in both themes.
    public static readonly Color Teal = Rgb(0x0E7490);
    public static readonly Color TealHover = Rgb(0x0F86A6);
    public static readonly Color TealPressed = Rgb(0x0B5D73);
    public static readonly Color Green = Rgb(0x16A34A);
    public static readonly Color Amber = Rgb(0xD97706);
    public static readonly Color Red = Rgb(0xDC2626);
    public static readonly Color Grey = Rgb(0x94A3B8);

    public Color Window { get; private init; }
    public Color Card { get; private init; }
    public Color Text { get; private init; }
    public Color SecondaryText { get; private init; }
    public Color Hairline { get; private init; }
    /// <summary>Plain buttons and the selected part of a segmented control.</summary>
    public Color Control { get; private init; }
    public Color ControlHover { get; private init; }
    public Color ControlPressed { get; private init; }
    public Color ControlBorder { get; private init; }
    /// <summary>The groove of a switch that is off, and of a segmented control.</summary>
    public Color Groove { get; private init; }
    public Color DisabledText { get; private init; }
    public bool IsDark { get; private init; }

    public static readonly Palette Light = new()
    {
        Window = Rgb(0xFFFFFF),
        Card = Rgb(0xF1F5F9),
        Text = Rgb(0x0F172A),
        SecondaryText = Rgb(0x64748B),
        Hairline = Rgb(0xE2E8F0),
        Control = Rgb(0xFFFFFF),
        ControlHover = Rgb(0xF8FAFC),
        ControlPressed = Rgb(0xE2E8F0),
        ControlBorder = Rgb(0xCBD5E1),
        Groove = Rgb(0xCBD5E1),
        DisabledText = Rgb(0x94A3B8),
        IsDark = false,
    };

    public static readonly Palette Dark = new()
    {
        Window = Rgb(0x1E293B),
        Card = Rgb(0x283548),
        Text = Rgb(0xF1F5F9),
        SecondaryText = Rgb(0x94A3B8),
        Hairline = Rgb(0x334155),
        Control = Rgb(0x334155),
        ControlHover = Rgb(0x3D4D63),
        ControlPressed = Rgb(0x475569),
        ControlBorder = Rgb(0x475569),
        Groove = Rgb(0x475569),
        DisabledText = Rgb(0x64748B),
        IsDark = true,
    };

    /// <summary>The palette for Windows' current "choose your app mode" setting.</summary>
    public static Palette Current => AppsUseLightTheme() ? Light : Dark;

    /// <summary>The header's diagonal gradient, top-left to bottom-right.</summary>
    public static (Color From, Color To) Header(Mood mood) => mood switch
    {
        Mood.Following => (Rgb(0x0E7490), Rgb(0x312E81)),
        Mood.Resting => (Rgb(0x475569), Rgb(0x1E293B)),
        _ => (Rgb(0xD97706), Rgb(0x9A3412)),
    };

    public static Color Dot(PanelLevel level) => level switch
    {
        PanelLevel.Good => Green,
        PanelLevel.Fair => Amber,
        PanelLevel.Bad => Red,
        _ => Grey,
    };

    public static Color Rgb(int hex) => Color.FromArgb(0xFF, (hex >> 16) & 0xFF, (hex >> 8) & 0xFF, hex & 0xFF);

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>False when the user has chosen the dark mode for apps.</summary>
    private static bool AppsUseLightTheme() => ReadFlag("AppsUseLightTheme");

    /// <summary>False when the taskbar is dark, which is where the tray icon sits.</summary>
    public static bool TaskbarIsLight() => ReadFlag("SystemUsesLightTheme", missing: false);

    private static bool ReadFlag(string name, bool missing = true)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(name) is int value ? value != 0 : missing;
        }
        catch (Exception)
        {
            return missing;
        }
    }
}
