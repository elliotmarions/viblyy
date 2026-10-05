using Avalonia.Controls;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Viblyy.Mac.Ui;

/// <summary>
/// The window's icons: the extension's own set (extension/src/ui/options.html, the g- symbols),
/// lines of 1.4 on a square of 16, and the ones the Windows window takes from Segoe Fluent
/// Icons drawn the same way. A Mac has no such font, and SF Symbols are not a font an app
/// can type with.
/// </summary>
public static class Icons
{
    private const string Ring = "M2.25 8a5.75 5.75 0 1 0 11.5 0a5.75 5.75 0 1 0 -11.5 0";

    public const string Terminal = "M3.5 3h9a1.5 1.5 0 0 1 1.5 1.5v7a1.5 1.5 0 0 1 -1.5 1.5h-9a1.5 1.5 0 0 1 -1.5 -1.5v-7a1.5 1.5 0 0 1 1.5 -1.5z M4.75 6.25l2 1.75l-2 1.75 M8.25 10h3";
    public const string Chat = "M8 2.5c3.2 0 5.75 2.1 5.75 4.8s-2.55 4.8 -5.75 4.8c-.6 0 -1.2 -.07 -1.75 -.2l-2.75 1.6l.7 -2.5c-1.2 -.9 -1.95 -2.2 -1.95 -3.7c0 -2.7 2.55 -4.8 5.75 -4.8z M5.75 6.4h4.5 M5.75 8.6h3";
    public const string Globe = Ring + " M2.25 8h11.5 M8 2.25c-3 3.2 -3 8.3 0 11.5 M8 2.25c3 3.2 3 8.3 0 11.5";
    public const string Desktop = "M3.5 3h9a1.5 1.5 0 0 1 1.5 1.5v5a1.5 1.5 0 0 1 -1.5 1.5h-9a1.5 1.5 0 0 1 -1.5 -1.5v-5a1.5 1.5 0 0 1 1.5 -1.5z M6 13.5h4 M8 11v2.5";
    public const string Music = "M6 11.75v-7.75l6.25 -1.25v7.75 M6 11.75a1.6 1.6 0 1 1 -3.2 0a1.6 1.6 0 1 1 3.2 0 M12.25 10.5a1.6 1.6 0 1 1 -3.2 0a1.6 1.6 0 1 1 3.2 0";
    public const string Volume = "M2.5 6.25h2l3 -2.5v8.5l-3 -2.5h-2z M10 6.1a2.7 2.7 0 0 1 0 3.8 M11.75 4.35a5.2 5.2 0 0 1 0 7.3";
    public const string VolumeLow = "M3.5 6.25h2l3 -2.5v8.5l-3 -2.5h-2z M11 6.1a2.7 2.7 0 0 1 0 3.8";
    public const string Filter = "M2.5 3.25h11l-4 5v4.5l-3 -1.5v-3z";
    public const string Power = "M8 2.25v5.5 M4.6 4.4a5.25 5.25 0 1 0 6.8 0";
    public const string Theme = Ring + " M8 2.25v11.5 M8 4.5l3.9 -.6 M8 8h5.6 M8 11.5l3.9 .6";
    public const string Contact = "M10.5 5.75a2.5 2.5 0 1 1 -5 0a2.5 2.5 0 1 1 5 0 M3 13.25c.6 -2.4 2.6 -3.75 5 -3.75s4.4 1.35 5 3.75";
    public const string Delete = "M3 4.5h10 M6.25 4.5v-1.5h3.5v1.5 M4.25 4.5l.6 8.5h6.3l.6 -8.5";
    public const string Document = "M4 2.25h5l3 3v8.5h-8z M9 2.25v3h3 M6 8.5h4 M6 10.75h4";
    public const string Shield = "M8 2l-5 1.75v3.75c0 3 2.1 5.4 5 6.5c2.9 -1.1 5 -3.5 5 -6.5v-3.75z";
    public const string Info = Ring + " M8 7.25v3.75 M8 5v.1";
    public const string Update = "M8 2.5v7.5 M5 7.25l3 3l3 -3 M3 13h10";
    public const string Players = "M5.5 2.5h5a1.5 1.5 0 0 1 1.5 1.5v8a1.5 1.5 0 0 1 -1.5 1.5h-5a1.5 1.5 0 0 1 -1.5 -1.5v-8a1.5 1.5 0 0 1 1.5 -1.5z M9.75 9.5a1.75 1.75 0 1 1 -3.5 0a1.75 1.75 0 1 1 3.5 0 M8 5v.1";
    public const string Close = "M4 4l8 8 M12 4l-8 8";
    public const string Check = "M3.5 8.5l3 3l6 -6.75";

    /// <summary>A session's tile: the chat, a tab in the browser, or a terminal.</summary>
    public static string For(SessionInfo s) =>
        s.Source is Sources.ClaudeDesktop or CodexRollout.ChatGptSource ? Chat
        : s.Source == Sources.Browser ? Globe
        : Terminal;

    public static Control Draw(string data, Color ink, double size = 16) => new Viewbox
    {
        Width = size,
        Height = size,
        Child = new Canvas
        {
            Width = 16,
            Height = 16,
            Children =
            {
                new Path
                {
                    Data = Geometry.Parse(data),
                    Stroke = new SolidColorBrush(ink),
                    StrokeThickness = 1.4,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                },
            },
        },
    };
}
