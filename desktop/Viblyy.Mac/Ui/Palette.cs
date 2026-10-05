using Avalonia.Media;

namespace Viblyy.Mac.Ui;

/// <summary>
/// The window's colours: the Windows window's (Viblyy/Ui/Theme.cs), which are the extension's
/// own tokens (extension/src/ui/theme.css), light and dark, so the three look like one.
/// Nothing in the window invents a colour.
/// </summary>
public sealed record Palette(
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
        Brand: Hex(0x2e2a5d), BrandEdge: Hex(0x4a4585), BrandInk: Hex(0x9895bb), OnBrand: Colors.White,
        Ok: Hex(0x34d399), Warn: Hex(0xfbbf24), Claude: Hex(0xd97757), ClaudeSoft: Hex(0x2e2731),
        InfoBack: Hex(0x1a2233), InfoInk: Hex(0x9ec3ff), CurveFill: Hex(0x242a3c), Grid: Hex(0x232d42));

    public static readonly Palette Light = new(
        IsDark: false,
        Page: Hex(0xf7f8fc), Card: Hex(0xffffff), CardHover: Hex(0xeff1f8), Line: Hex(0xe3e7f0), Line2: Hex(0xcbd2e1),
        Text: Hex(0x131824), Text2: Hex(0x4d5875), Text3: Hex(0x626c86),
        Brand: Hex(0x2e2a5d), BrandEdge: Hex(0x2e2a5d), BrandInk: Hex(0x2e2a5d), OnBrand: Colors.White,
        Ok: Hex(0x047857), Warn: Hex(0xb45309), Claude: Hex(0xae5130), ClaudeSoft: Hex(0xf7eeea),
        InfoBack: Hex(0xeaf1fb), InfoInk: Hex(0x0f4c9c), CurveFill: Hex(0xf1f0f4), Grid: Hex(0xe3e7f0));

    /// <summary>The palette to draw with now: the Theme chosen in Settings, Dark until one is.</summary>
    public static Palette Current => Of(Prefs.ReadTheme());

    public static Palette Of(AppTheme theme) => theme == AppTheme.Dark ? Dark : Light;

    /// <summary>Halfway, or any other part of the way, from one colour to another: a hover, a press.</summary>
    public static Color Mix(Color from, Color to, double part) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * part),
        (byte)Math.Round(from.G + (to.G - from.G) * part),
        (byte)Math.Round(from.B + (to.B - from.B) * part));

    private static Color Hex(int rgb) => Color.FromRgb((byte)((rgb >> 16) & 0xff), (byte)((rgb >> 8) & 0xff), (byte)(rgb & 0xff));
}
