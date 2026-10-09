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
        Subtitle = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 20);
        Title = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 28);
        TitleLarge = Make(Variable ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 40);
        Icons = Make(Installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets", 16);
        SmallIcons = Make(Installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets", 12);
    }

    public float Scale { get; }
    public Font Caption { get; }
    public Font CaptionStrong { get; }
    public Font Body { get; }
    public Font BodyStrong { get; }
    public Font Subtitle { get; }
    public Font Title { get; }

    /// <summary>Title large on the Windows ramp: the music's level on the Now page, and nothing else.</summary>
    public Font TitleLarge { get; }
    public Font Icons { get; }
    public Font SmallIcons { get; }

    private Font Make(string family, float px) => new(family, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel);

    public void Dispose()
    {
        foreach (var f in new[] { Caption, CaptionStrong, Body, BodyStrong, Subtitle, Title, TitleLarge, Icons, SmallIcons }) f.Dispose();
    }
}

/// <summary>Segoe Fluent Icons glyphs, the icon set Windows itself draws with.</summary>
internal static class Glyph
{
    public const string Terminal = "\uE756";
    public const string Chat = "\uE8BD";
    public const string Power = "\uE7E8";
    public const string Document = "\uE8A5";
    public const string Shield = "\uEA18";
    public const string Filter = "\uE71C";
    public const string Info = "\uE946";
    public const string Close = "\uE711";
    public const string Check = "\uE73E";
    public const string Music = "\uE8D6";
    public const string Settings = "\uE713";
    public const string Volume = "\uE767";
    public const string VolumeLow = "\uE993";
    public const string Globe = "\uE774";
    public const string Pause = "\uE769";
    public const string Theme = "\uE790";
    public const string Contact = "\uE77B";
    public const string Delete = "\uE74D";
    public const string Link = "\uE71B";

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
