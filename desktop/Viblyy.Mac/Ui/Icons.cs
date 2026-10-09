using Avalonia.Controls;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Viblyy.Mac.Ui;

/// <summary>
/// The window's icons, drawn for Viblyy: path data on a square of 16, a line of 1.4 with
/// round ends like the curve in the mark, and after a bar what is filled rather than drawn.
/// No icon font and no library; SF Symbols are not a font an app can type with. The Windows
/// app (Viblyy/Ui/Theme.cs, Glyph) and the extension's pages hold the same paths, and
/// tools/verify-glyphs.mjs holds the three together.
/// </summary>
public static class Icons
{
    private const string Ring = "M2.25 8a5.75 5.75 0 1 0 11.5 0a5.75 5.75 0 1 0 -11.5 0";
    private const string Dot = "M8.7 5a.7 .7 0 1 0 -1.4 0a.7 .7 0 1 0 1.4 0";

    public const string Terminal = "M4 3h8a2 2 0 0 1 2 2v6a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-6a2 2 0 0 1 2 -2z M4.75 6.5l2 1.75l-2 1.75 M8.5 10.25h2.75";
    public const string Chat = "M4.5 2.75h7a2.25 2.25 0 0 1 2.25 2.25v3.5a2.25 2.25 0 0 1 -2.25 2.25h-3.5l-3 2.5v-2.5h-.5a2.25 2.25 0 0 1 -2.25 -2.25v-3.5a2.25 2.25 0 0 1 2.25 -2.25z M5.5 5.6h5 M5.5 7.9h3";
    public const string Globe = Ring + " M2.25 8h11.5 M8 2.25c-2.9 3.2 -2.9 8.3 0 11.5 M8 2.25c2.9 3.2 2.9 8.3 0 11.5";
    public const string Desktop = "M3.75 2.75h8.5a1.75 1.75 0 0 1 1.75 1.75v5a1.75 1.75 0 0 1 -1.75 1.75h-8.5a1.75 1.75 0 0 1 -1.75 -1.75v-5a1.75 1.75 0 0 1 1.75 -1.75z M5.75 13.5h4.5 M8 11.25v2.25";
    public const string Music = "M6 11.5v-7.5l6.5 -1.5v7.5 M6 11.5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0 M12.5 10a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0";
    public const string Volume = "M2.5 6.25h2.25l3.25 -2.75v9l-3.25 -2.75h-2.25z M10.25 6.1a2.7 2.7 0 0 1 0 3.8 M12 4.35a5.2 5.2 0 0 1 0 7.3";
    public const string VolumeLow = "M3.5 6.25h2.25l3.25 -2.75v9l-3.25 -2.75h-2.25z M11.25 6.1a2.7 2.7 0 0 1 0 3.8";
    public const string Filter = "M2.5 3.5h11l-4.25 5v4l-2.5 -1.25v-2.75z";
    public const string Power = "M8 2.25v5.25 M4.75 4.25a5.25 5.25 0 1 0 6.5 0";
    public const string Theme = Ring + "|M8 2.25a5.75 5.75 0 0 0 0 11.5z";
    public const string Contact = "M10.5 5.5a2.5 2.5 0 1 1 -5 0a2.5 2.5 0 1 1 5 0 M3 13.5c.5 -2.5 2.5 -4 5 -4c2.5 0 4.5 1.5 5 4";
    public const string Delete = "M2.75 4.5h10.5 M6.25 4.5v-1.5h3.5v1.5 M4 4.5l.6 8.1a1 1 0 0 0 1 .9h4.8a1 1 0 0 0 1 -.9l.6 -8.1";
    public const string Document = "M5.25 2.25h3.5l3.25 3.25v7a1.25 1.25 0 0 1 -1.25 1.25h-5.5a1.25 1.25 0 0 1 -1.25 -1.25v-9a1.25 1.25 0 0 1 1.25 -1.25z M8.75 2.5v3h3.25 M6.25 8.5h3.5 M6.25 10.75h3.5";
    public const string Shield = "M8 2l-5 1.75v3.75c0 3 2.1 5.4 5 6.5c2.9 -1.1 5 -3.5 5 -6.5v-3.75z";
    public const string Info = Ring + " M8 7.25v3.75|" + Dot;
    public const string Update = "M8 2.5v7.5 M5 7.25l3 3l3 -3 M3 13.25h10";
    public const string Players = "M5.75 2.25h4.5a1.75 1.75 0 0 1 1.75 1.75v8a1.75 1.75 0 0 1 -1.75 1.75h-4.5a1.75 1.75 0 0 1 -1.75 -1.75v-8a1.75 1.75 0 0 1 1.75 -1.75z M9.75 9.5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0|" + Dot;
    public const string Settings = "M2.5 5h5.75 M11.75 5h1.75 M11.75 5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0 M2.5 11h1.75 M7.75 11h5.75 M7.75 11a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0";
    public const string Link = "M6.75 5.25h-1.5a2.75 2.75 0 0 0 0 5.5h1.5 M9.25 5.25h1.5a2.75 2.75 0 0 1 0 5.5h-1.5 M5.75 8h4.5";
    public const string Close = "M4 4l8 8 M12 4l-8 8";
    public const string Check = "M3.25 8.5l3.25 3.25l6.25 -7";

    /// <summary>A session's tile: the chat, a tab in the browser, or a terminal.</summary>
    public static string For(SessionInfo s) =>
        s.Source is Sources.ClaudeDesktop or CodexRollout.ChatGptSource ? Chat
        : s.Source == Sources.Browser ? Globe
        : Terminal;

    public static Control Draw(string data, Color ink, double size = 16)
    {
        var parts = data.Split('|');
        var canvas = new Canvas
        {
            Width = 16,
            Height = 16,
            Children =
            {
                new Path
                {
                    Data = Geometry.Parse(parts[0]),
                    Stroke = new SolidColorBrush(ink),
                    StrokeThickness = 1.4,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                },
            },
        };
        if (parts.Length > 1) canvas.Children.Add(new Path { Data = Geometry.Parse(parts[1]), Fill = new SolidColorBrush(ink) });
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }
}
