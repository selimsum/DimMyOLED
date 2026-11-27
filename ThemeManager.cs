using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace DimMyOLED;

internal interface IFluentThemed
{
    void ApplyTheme(ThemePalette palette);
}

internal sealed class ThemePalette
{
    public required bool IsDark { get; init; }
    public required Color WindowBackground { get; init; }
    public required Color CardSurface { get; init; }
    public required Color CardBorder { get; init; }
    public required Color Divider { get; init; }

    public required Color ControlFill { get; init; }
    public required Color ControlHoverFill { get; init; }
    public required Color ControlPressedFill { get; init; }
    public required Color ControlDisabledFill { get; init; }
    public required Color ControlBorder { get; init; }
    public required Color ControlElevationEdge { get; init; }
    public required Color ControlStrongBorder { get; init; }

    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextDisabled { get; init; }

    public required Color Accent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentPressed { get; init; }
    public required Color AccentText { get; init; }
    public required Color TextOnAccent { get; init; }

    public required Color TrackRest { get; init; }
    public required Color SliderThumbFill { get; init; }
    public required Color SliderThumbBorder { get; init; }

    public required Color MenuBackground { get; init; }
    public required Color MenuBorder { get; init; }
    public required Color MenuItemHover { get; init; }
    public required Color ErrorText { get; init; }

    public required Color PillBrightFg { get; init; }
    public required Color PillBrightBg { get; init; }
    public required Color PillDimFg { get; init; }
    public required Color PillDimBg { get; init; }
    public required Color PillPausedFg { get; init; }
    public required Color PillPausedBg { get; init; }
    public required Color PillStandbyFg { get; init; }
    public required Color PillStandbyBg { get; init; }
}

internal static class ThemeManager
{
    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static readonly Lazy<HashSet<string>> InstalledFontFamilies = new(() =>
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (FontFamily family in FontFamily.Families)
            {
                names.Add(family.Name);
            }
        }
        catch
        {
            // Ignore font enumeration failures and fall back to Segoe UI.
        }
        return names;
    });

    public static ThemePalette LightPalette { get; } = new()
    {
        IsDark = false,
        WindowBackground = Color.FromArgb(243, 243, 243),   // #F3F3F3
        CardSurface = Color.FromArgb(255, 255, 255),        // #FFFFFF
        CardBorder = Color.FromArgb(229, 229, 229),         // #E5E5E5
        Divider = Color.FromArgb(224, 224, 224),            // #E0E0E0

        ControlFill = Color.FromArgb(255, 255, 255),        // #FFFFFF
        ControlHoverFill = Color.FromArgb(246, 246, 246),   // #F6F6F6
        ControlPressedFill = Color.FromArgb(240, 240, 240), // #F0F0F0
        ControlDisabledFill = Color.FromArgb(245, 245, 245),// #F5F5F5
        ControlBorder = Color.FromArgb(209, 209, 209),      // #D1D1D1
        ControlElevationEdge = Color.FromArgb(180, 180, 180), // #B4B4B4
        ControlStrongBorder = Color.FromArgb(134, 134, 134), // #868686

        TextPrimary = Color.FromArgb(26, 26, 26),           // #1A1A1A
        TextSecondary = Color.FromArgb(93, 93, 93),         // #5D5D5D
        TextDisabled = Color.FromArgb(158, 158, 158),       // #9E9E9E

        Accent = Color.FromArgb(0, 95, 184),                // #005FB8
        AccentHover = Color.FromArgb(25, 110, 192),         // #196EC0
        AccentPressed = Color.FromArgb(49, 125, 200),       // #317DC8
        AccentText = Color.FromArgb(0, 62, 146),            // #003E92
        TextOnAccent = Color.FromArgb(255, 255, 255),       // #FFFFFF

        TrackRest = Color.FromArgb(138, 138, 138),          // #8A8A8A
        SliderThumbFill = Color.FromArgb(255, 255, 255),    // #FFFFFF
        SliderThumbBorder = Color.FromArgb(180, 180, 180),  // #B4B4B4

        MenuBackground = Color.FromArgb(249, 249, 249),     // #F9F9F9
        MenuBorder = Color.FromArgb(217, 217, 217),         // #D9D9D9
        MenuItemHover = Color.FromArgb(236, 236, 236),      // #ECECEC
        ErrorText = Color.FromArgb(196, 43, 28),            // #C42B1C

        PillBrightFg = Color.FromArgb(0, 95, 184),          // #005FB8
        PillBrightBg = Color.FromArgb(232, 243, 252),       // #E8F3FC
        PillDimFg = Color.FromArgb(138, 75, 8),             // #8A4B08
        PillDimBg = Color.FromArgb(255, 244, 206),          // #FFF4CE
        PillPausedFg = Color.FromArgb(82, 82, 82),          // #525252
        PillPausedBg = Color.FromArgb(234, 234, 234),       // #EAEAEA
        PillStandbyFg = Color.FromArgb(0, 95, 184),         // #005FB8
        PillStandbyBg = Color.FromArgb(238, 244, 250)       // #EEF4FA
    };

    public static ThemePalette DarkPalette { get; } = new()
    {
        IsDark = true,
        WindowBackground = Color.FromArgb(32, 32, 32),      // #202020
        CardSurface = Color.FromArgb(43, 43, 43),           // #2B2B2B
        CardBorder = Color.FromArgb(58, 58, 58),            // #3A3A3A
        Divider = Color.FromArgb(62, 62, 62),               // #3E3E3E

        ControlFill = Color.FromArgb(54, 54, 54),           // #363636
        ControlHoverFill = Color.FromArgb(63, 63, 63),      // #3F3F3F
        ControlPressedFill = Color.FromArgb(48, 48, 48),    // #303030
        ControlDisabledFill = Color.FromArgb(45, 45, 45),   // #2D2D2D
        ControlBorder = Color.FromArgb(74, 74, 74),         // #4A4A4A
        ControlElevationEdge = Color.FromArgb(90, 90, 90),  // #5A5A5A
        ControlStrongBorder = Color.FromArgb(154, 154, 154),// #9A9A9A

        TextPrimary = Color.FromArgb(255, 255, 255),        // #FFFFFF
        TextSecondary = Color.FromArgb(197, 197, 197),      // #C5C5C5
        TextDisabled = Color.FromArgb(120, 120, 120),       // #787878

        Accent = Color.FromArgb(96, 205, 255),              // #60CDFF
        AccentHover = Color.FromArgb(87, 188, 235),         // #57BCEB
        AccentPressed = Color.FromArgb(78, 170, 214),       // #4EAAD6
        AccentText = Color.FromArgb(153, 235, 255),         // #99EBFF
        TextOnAccent = Color.FromArgb(0, 0, 0),             // #000000

        TrackRest = Color.FromArgb(117, 117, 117),          // #757575
        SliderThumbFill = Color.FromArgb(69, 69, 69),       // #454545
        SliderThumbBorder = Color.FromArgb(85, 85, 85),     // #555555

        MenuBackground = Color.FromArgb(44, 44, 44),        // #2C2C2C
        MenuBorder = Color.FromArgb(69, 69, 69),            // #454545
        MenuItemHover = Color.FromArgb(56, 56, 56),         // #383838
        ErrorText = Color.FromArgb(255, 153, 164),          // #FF99A4

        PillBrightFg = Color.FromArgb(153, 235, 255),       // #99EBFF
        PillBrightBg = Color.FromArgb(24, 53, 69),          // #183545
        PillDimFg = Color.FromArgb(252, 225, 0),            // #FCE100
        PillDimBg = Color.FromArgb(67, 53, 25),             // #433519
        PillPausedFg = Color.FromArgb(212, 212, 212),       // #D4D4D4
        PillPausedBg = Color.FromArgb(58, 58, 58),          // #3A3A3A
        PillStandbyFg = Color.FromArgb(153, 235, 255),      // #99EBFF
        PillStandbyBg = Color.FromArgb(37, 51, 64)          // #253340
    };

    public static bool IsSystemDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath);
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Fall back to light mode if registry access fails.
        }
        return false;
    }

    public static bool IsSystemTaskbarDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath);
            if (key?.GetValue("SystemUsesLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Fall back to dark taskbar contrast.
        }
        return true;
    }

    public static ThemePalette GetPalette(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Dark => DarkPalette,
        AppThemeMode.Light => LightPalette,
        _ => IsSystemDarkMode() ? DarkPalette : LightPalette
    };

    public static bool IsWindows11OrLater => Environment.OSVersion.Version.Build >= 22000;

    public static int ColorToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public static Color ResolveOpaqueBackColor(Control control, Color fallback)
    {
        Control? current = control.Parent;
        while (current is not null)
        {
            if (current.BackColor.A == 255)
            {
                return current.BackColor;
            }
            current = current.Parent;
        }
        return fallback;
    }

    public static void ApplyWindowChrome(
        IntPtr hwnd,
        ThemePalette palette,
        bool useSmallCorners = false,
        bool applyCaptionColor = true,
        Color? borderColor = null)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        int useDark = palette.IsDark ? 1 : 0;
        _ = NativeMethods.DwmSetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref useDark,
            sizeof(int));

        int corner = useSmallCorners ? NativeMethods.DWMWCP_ROUNDSMALL : NativeMethods.DWMWCP_ROUND;
        _ = NativeMethods.DwmSetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref corner,
            sizeof(int));

        if (borderColor is Color bc)
        {
            int borderColorRef = ColorToColorRef(bc);
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_BORDER_COLOR,
                ref borderColorRef,
                sizeof(int));
        }

        if (applyCaptionColor)
        {
            int captionColor = ColorToColorRef(palette.WindowBackground);
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_CAPTION_COLOR,
                ref captionColor,
                sizeof(int));

            int textColor = ColorToColorRef(palette.TextPrimary);
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_TEXT_COLOR,
                ref textColor,
                sizeof(int));
        }
    }

    public static Font CreateDisplayFont(float sizePt, FontStyle style = FontStyle.Bold) =>
        CreateFont("Segoe UI Variable Display", sizePt, style);

    public static Font CreateBodyFont(float sizePt, FontStyle style = FontStyle.Regular) =>
        CreateFont("Segoe UI Variable Text", sizePt, style);

    public static Font CreateSmallFont(float sizePt, FontStyle style = FontStyle.Regular) =>
        CreateFont("Segoe UI Variable Small", sizePt, style);

    private static Font CreateFont(string preferredFamily, float sizePt, FontStyle style)
    {
        string family = InstalledFontFamilies.Value.Contains(preferredFamily)
            ? preferredFamily
            : "Segoe UI";
        return new Font(family, sizePt, style);
    }

    public static GraphicsPath CreateRoundedRectPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return path;
        }

        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
        if (r <= 0.01f)
        {
            path.AddRectangle(rect);
            return path;
        }

        float d = r * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }
}
