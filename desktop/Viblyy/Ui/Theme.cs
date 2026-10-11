using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Viblyy.Ui;

/// <summary>
/// The window's colours: the extension's own tokens (extension/src/ui/theme.css), light and
/// dark, so the two products look like one. Nothing in the window invents a colour.
/// </summary>
internal sealed record Palette(
    bool IsDark,
    Color Page, Color Card, Color CardHover, Color Line, Color Line2,
    Color Text, Color Text2, Color Text3,
    Color Brand, Color BrandEdge, Color BrandInk, Color OnBrand,
    Color Ok, Color Warn, Color Claude, Color ClaudeSoft,
    Color InfoBack, Color InfoInk, Color CurveFill, Color Grid)
{
    public static readonly Palette Dark = new(
        IsDark: true,
        Page: Hex(0x0b0f17), Card: Hex(0x141b2b), CardHover: Hex(0x1b2436), Line: Hex(0x232d42), Line2: Hex(0x33405b),
        Text: Hex(0xeaeef6), Text2: Hex(0xa2adc2), Text3: Hex(0x8590a6),
        Brand: Hex(0x2e2a5d), BrandEdge: Hex(0x4a4585), BrandInk: Hex(0x9895bb), OnBrand: Color.White,
        Ok: Hex(0x34d399), Warn: Hex(0xfbbf24), Claude: Hex(0xd97757), ClaudeSoft: Hex(0x2e2731),
        InfoBack: Hex(0x1a2233), InfoInk: Hex(0x9ec3ff), CurveFill: Hex(0x242a3c), Grid: Hex(0x232d42));

    public static readonly Palette Light = new(
        IsDark: false,
        Page: Hex(0xf7f8fc), Card: Hex(0xffffff), CardHover: Hex(0xeff1f8), Line: Hex(0xe3e7f0), Line2: Hex(0xcbd2e1),
        Text: Hex(0x131824), Text2: Hex(0x4d5875), Text3: Hex(0x626c86),
        Brand: Hex(0x2e2a5d), BrandEdge: Hex(0x2e2a5d), BrandInk: Hex(0x2e2a5d), OnBrand: Color.White,
        Ok: Hex(0x047857), Warn: Hex(0xb45309), Claude: Hex(0xae5130), ClaudeSoft: Hex(0xf7eeea),
        InfoBack: Hex(0xeaf1fb), InfoInk: Hex(0x0f4c9c), CurveFill: Hex(0xf1f0f4), Grid: Hex(0xe3e7f0));

    /// <summary>The palette to draw with now: the Theme chosen in Settings, Dark until one is.</summary>
    public static Palette Current => UseDark() ? Dark : Light;

    /// <summary>
    /// <c>VIBLYY_THEME</c> first, <c>light</c> or <c>dark</c> — for taking the Store screenshots
    /// in both without changing anyone's setting. Then the Theme chosen in Settings.
    /// </summary>
    public static bool UseDark()
    {
        var forced = Environment.GetEnvironmentVariable("VIBLYY_THEME");
        if (string.Equals(forced, "dark", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(forced, "light", StringComparison.OrdinalIgnoreCase)) return false;

        return Prefs.ReadTheme() == AppTheme.Dark;
    }

    private static Color Hex(int rgb) => Color.FromArgb(0xff, (rgb >> 16) & 0xff, (rgb >> 8) & 0xff, rgb & 0xff);
}

/// <summary>
/// The Windows 11 type ramp in Segoe UI Variable, at the window's scale. Regular for text and
/// Semibold for titles, never Bold. On Windows 10, where the variable font is missing, the
/// same sizes in Segoe UI.
///
/// GDI knows the variable font's weights as families of their own, with names cut at 31
/// characters — "Segoe UI Variable Display Semib" is the real name, not a typo.
/// </summary>
internal sealed class TypeRamp : IDisposable
{
    private static readonly HashSet<string> Installed =
        new InstalledFontCollection().Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly bool Variable = Installed.Contains("Segoe UI Variable Text");

    public TypeRamp(float scale)
    {
        Scale = scale;
        Caption = Make(Variable ? "Segoe UI Variable Small" : "Segoe UI", 12);
        Body = Make(Variable ? "Segoe UI Variable Text" : "Segoe UI", 14);
        BodyStrong = Make(Variable ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold", 14);
        CaptionStrong = Make(Variable ? "Segoe UI Variable Small Semibol" : "Segoe UI Semibold", 12);
        BodyLarge = Make(Variable ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold", 18);
        Subtitle = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 20);
        Title = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 28);
        TitleLarge = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 40);
        Icons = (int)Math.Round(20 * scale);
        SmallIcons = (int)Math.Round(14 * scale);
    }

    public float Scale { get; }
    public Font Caption { get; }
    public Font CaptionStrong { get; }
    public Font Body { get; }
    public Font BodyStrong { get; }

    /// <summary>Body large on the Windows ramp, in semibold: the one button a cover asks to be pressed.</summary>
    public Font BodyLarge { get; }
    public Font Subtitle { get; }
    public Font Title { get; }

    /// <summary>Title large on the Windows ramp: the music's level on the Now page, and nothing else.</summary>
    public Font TitleLarge { get; }

    /// <summary>
    /// The side of a glyph on a row or a tile, and of one inside a button or a tick's disc.
    /// Sizes and not fonts: the glyphs are drawn (<see cref="Glyph"/>).
    /// </summary>
    public int Icons { get; }
    public int SmallIcons { get; }

    private Font Make(string family, float px) => new(family, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel);

    public void Dispose()
    {
        foreach (var f in new[] { Caption, CaptionStrong, Body, BodyStrong, BodyLarge, Subtitle, Title, TitleLarge }) f.Dispose();
    }
}

/// <summary>
/// The window's glyphs, drawn for Viblyy: path data on a square of 16, a line of 1.4 with
/// round ends like the curve in the mark, and after a bar what is filled rather than drawn.
/// No icon font and no library. The Mac app (Viblyy.Mac/Ui/Icons.cs) and the extension's
/// pages hold the same paths, and tools/verify-glyphs.mjs holds the three together \u2014 and to
/// what <see cref="PathData"/> can read. <see cref="Shapes.Glyph"/> draws one.
/// </summary>
internal static class Glyph
{
    private const string Ring = "M2.25 8a5.75 5.75 0 1 0 11.5 0a5.75 5.75 0 1 0 -11.5 0";
    private const string Dot = "M8.7 5a.7 .7 0 1 0 -1.4 0a.7 .7 0 1 0 1.4 0";

    public const string Terminal = "M4 3h8a2 2 0 0 1 2 2v6a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-6a2 2 0 0 1 2 -2z M4.75 6.5l2 1.75l-2 1.75 M8.5 10.25h2.75";
    public const string Chat = "M4.5 2.75h7a2.25 2.25 0 0 1 2.25 2.25v3.5a2.25 2.25 0 0 1 -2.25 2.25h-3.5l-3 2.5v-2.5h-.5a2.25 2.25 0 0 1 -2.25 -2.25v-3.5a2.25 2.25 0 0 1 2.25 -2.25z M5.5 5.6h5 M5.5 7.9h3";
    public const string Power = "M8 2.25v5.25 M4.75 4.25a5.25 5.25 0 1 0 6.5 0";
    public const string Document = "M5.25 2.25h3.5l3.25 3.25v7a1.25 1.25 0 0 1 -1.25 1.25h-5.5a1.25 1.25 0 0 1 -1.25 -1.25v-9a1.25 1.25 0 0 1 1.25 -1.25z M8.75 2.5v3h3.25 M6.25 8.5h3.5 M6.25 10.75h3.5";
    public const string Shield = "M8 2l-5 1.75v3.75c0 3 2.1 5.4 5 6.5c2.9 -1.1 5 -3.5 5 -6.5v-3.75z";
    public const string Filter = "M2.5 3.5h11l-4.25 5v4l-2.5 -1.25v-2.75z";
    public const string Info = Ring + " M8 7.25v3.75|" + Dot;
    public const string Close = "M4 4l8 8 M12 4l-8 8";
    public const string Check = "M3.25 8.5l3.25 3.25l6.25 -7";
    public const string Music = "M6 11.5v-7.5l6.5 -1.5v7.5 M6 11.5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0 M12.5 10a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0";
    // Two sliders and not a cog: a cog's teeth run together on a square of 16, and the app is a volume control.
    public const string Settings = "M2.5 5h5.75 M11.75 5h1.75 M11.75 5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0 M2.5 11h1.75 M7.75 11h5.75 M7.75 11a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0";
    public const string Volume = "M2.5 6.25h2.25l3.25 -2.75v9l-3.25 -2.75h-2.25z M10.25 6.1a2.7 2.7 0 0 1 0 3.8 M12 4.35a5.2 5.2 0 0 1 0 7.3";
    public const string VolumeLow = "M3.5 6.25h2.25l3.25 -2.75v9l-3.25 -2.75h-2.25z M11.25 6.1a2.7 2.7 0 0 1 0 3.8";
    public const string Globe = Ring + " M2.25 8h11.5 M8 2.25c-2.9 3.2 -2.9 8.3 0 11.5 M8 2.25c2.9 3.2 2.9 8.3 0 11.5";
    public const string Pause = "M5.75 3.75v8.5 M10.25 3.75v8.5";
    public const string Theme = Ring + "|M8 2.25a5.75 5.75 0 0 0 0 11.5z";
    public const string Contact = "M10.5 5.5a2.5 2.5 0 1 1 -5 0a2.5 2.5 0 1 1 5 0 M3 13.5c.5 -2.5 2.5 -4 5 -4c2.5 0 4.5 1.5 5 4";
    public const string Delete = "M2.75 4.5h10.5 M6.25 4.5v-1.5h3.5v1.5 M4 4.5l.6 8.1a1 1 0 0 0 1 .9h4.8a1 1 0 0 0 1 -.9l.6 -8.1";
    public const string Link = "M6.75 5.25h-1.5a2.75 2.75 0 0 0 0 5.5h1.5 M9.25 5.25h1.5a2.75 2.75 0 0 1 0 5.5h-1.5 M5.75 8h4.5";

    /// <summary>A session's tile: the chat, a tab in the browser, or a terminal.</summary>
    public static string For(SessionInfo s) => s.Source switch
    {
        ClaudeDesktopWatcher.Source or CodexRollout.ChatGptSource => Chat,
        NativeHost.Source => Globe,
        _ => Terminal,
    };
}

/// <summary>What the window and every control in it draw with. One instance, swapped in place when the theme or the DPI changes.</summary>
internal sealed class Look
{
    public Palette P { get; set; } = Palette.Current;
    public TypeRamp T { get; set; } = new(1f);

    /// <summary>Logical pixels (96 dpi) to device pixels. Every size in the window goes through this.</summary>
    public int S(int px) => (int)Math.Round(px * T.Scale);
}

/// <summary>
/// The title bar, drawn by Windows in the window's own colours. Each call can fail on an
/// older build; the window looks right without them, so a failure is ignored.
/// </summary>
internal static class Dwm
{
    private const int UseImmersiveDarkMode = 20;
    private const int WindowCornerPreference = 33;
    private const int CaptionColor = 35;
    private const int TextColor = 36;
    private const int Round = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(IntPtr hwnd, Palette p)
    {
        Set(hwnd, UseImmersiveDarkMode, p.IsDark ? 1 : 0);
        Set(hwnd, WindowCornerPreference, Round);
        Set(hwnd, CaptionColor, ColorRef(p.Page));
        Set(hwnd, TextColor, ColorRef(p.Text2));
    }

    private static void Set(IntPtr hwnd, int attribute, int value)
    {
        try { _ = DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    /// <summary>The scroll bars of a page, in Explorer's dark or light style — the same ones File Explorer shows.</summary>
    public static void ScrollBars(Control c, Palette p)
    {
        if (!c.IsHandleCreated) return;
        try { _ = SetWindowTheme(c.Handle, p.IsDark ? "DarkMode_Explorer" : "Explorer", null); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}
