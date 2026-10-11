using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// Viblyy's mark, drawn and not loaded: the plate and the one stroke of tools/vibly.svg, the
/// volume curve itself — level, a rise, a dip below where it started, and level again.
/// </summary>
internal static class Mark
{
    private const string Stroke = "M13 64L20 64C30 64 30 43 40 43C55 43 55 85 70 85C81 85 81 64 92 64L115 64";

    /// <summary>The stroke's colour in the icon, on its plate in either theme.</summary>
    public static readonly Color Cream = Color.FromArgb(0xF5, 0xF4, 0xEF);

    /// <summary>The mark in a square of any size.</summary>
    public static void Draw(Graphics g, Palette p, Rectangle at)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var k = at.Width / 128f;
        g.TranslateTransform(at.X, at.Y);
        g.ScaleTransform(k, k);
        using (var plate = Shapes.Rounded(new Rectangle(0, 0, 128, 128), 28))
        using (var fill = new SolidBrush(p.Brand))
        using (var edge = new Pen(p.BrandEdge, 1 / k))
        {
            g.FillPath(fill, plate);
            g.DrawPath(edge, plate);
        }
        Line(g, 10);
        g.Restore(state);
    }

    /// <summary>The stroke alone, <paramref name="wide"/> across and in the middle of a box: the cover of the demo's player, as the site has it.</summary>
    public static void DrawStroke(Graphics g, Rectangle box, int wide)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var k = wide / 128f;
        g.TranslateTransform(box.X + (box.Width - wide) / 2f, box.Y + box.Height / 2f - 64 * k);
        g.ScaleTransform(k, k);
        Line(g, 11);
        g.Restore(state);
    }

    private static void Line(Graphics g, float width)
    {
        using var line = PathData.Parse(Stroke);
        using var pen = new Pen(Cream, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawPath(pen, line);
    }
}

/// <summary>
/// The sign-in and the welcome after it, which have nothing of the person's own to show yet:
/// two cards across the page in Now's proportions. On the left the mark and the name, the
/// words and what to press, over the brand's colour fading out of one corner. On the right
/// viblyy.com's demo, running (<see cref="DemoStage"/>). The Mac's SetupCard.Cover.
/// </summary>
internal static class Cover
{
    /// <summary>A cover's heading is drawn in the ramp's Title; what stands inside the left card starts this far in.</summary>
    public const int Pad = 40;

    /// <summary>The two cards' places in a page this wide and tall: 59 and 41 parts, 20 between, as Now's columns.</summary>
    public static (Rectangle Left, Rectangle Right) Columns(Look look, int width, int height)
    {
        var gap = look.S(20);
        var left = (width - gap) * 59 / 100;
        return (new Rectangle(0, 0, left, height), new Rectangle(left + gap, 0, width - gap - left, height));
    }

    private static Color Corner(Palette p) => Shapes.Mix(p.Card, p.Brand, p.IsDark ? 0.55f : 0.10f);

    /// <summary>
    /// The card's colour at a point of it, for what stands on it: a button clears its own
    /// box before it draws, and on a fade that box has to be the fade's colour there.
    /// </summary>
    public static Color ColorAt(Palette p, Rectangle card, Point at)
    {
        if (card.Width <= 0 || card.Height <= 0) return p.Card;
        // Along the diagonal the brush runs: 0 in the corner the colour comes from, gone at 0.62.
        float w = card.Width, h = card.Height;
        var along = ((at.X - card.X) * w + (at.Y - card.Y) * h) / (w * w + h * h);
        return Shapes.Mix(Corner(p), p.Card, Math.Clamp(along / 0.62f, 0f, 1f));
    }

    /// <summary>
    /// A cover's heading is the one place the window is bold: the ramp's Title large, 40, in
    /// the display face's bold, as the site's heading is in its heaviest. Every other title
    /// in the window is semibold. A second line is set in Georgia's italic, a face both
    /// Windows and a Mac have, so the two read as a statement and what follows from it, and
    /// alike in both apps (Elliot's choice among four, 2026-10-11; the colour of both is the
    /// text's, after a line in the music's two colours and a word underlined with the mark's
    /// stroke were tried and turned down the same day). On a window too narrow for a line at
    /// 40 both are the ramp's Title, 28. The caller lets go of the fonts.
    /// </summary>
    private static (Font First, Font Second) HeadingFonts(Look look, IReadOnlyList<string> lines, int width)
    {
        static int Wide(string line, Font font) => TextRenderer.MeasureText(line, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        foreach (var size in new[] { 40f, 28f })
        {
            var first = Face(["Segoe UI Variable Display", "Segoe UI"], size * look.T.Scale, FontStyle.Bold);
            var second = Second(size * look.T.Scale);
            if (size == 28f || (Wide(lines[0], first) <= width && lines.Skip(1).All(line => Wide(line, second) <= width))) return (first, second);
            first.Dispose();
            second.Dispose();
        }
        throw new InvalidOperationException();
    }

    private static Font Second(float pixels) => Face(["Georgia", "Times New Roman"], pixels, FontStyle.Italic);

    /// <summary>The first of these faces the PC has: asked for one that is not there, GDI+ answers with another.</summary>
    private static Font Face(string[] names, float pixels, FontStyle style)
    {
        foreach (var name in names)
        {
            var font = new Font(name, pixels, style, GraphicsUnit.Pixel);
            if (font.Name == name) return font;
            font.Dispose();
        }
        return new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, pixels, style, GraphicsUnit.Pixel);
    }

    public static int HeadingHeight(Look look, IReadOnlyList<string> lines, int width)
    {
        var (first, second) = HeadingFonts(look, lines, width);
        using (first)
        using (second)
            return first.Height + (lines.Count - 1) * second.Height;
    }

    /// <summary>A cover's heading, in the text's colour: its first line bold, and a second in its own face.</summary>
    public static void Heading(Graphics g, Look look, IReadOnlyList<string> lines, Point at, int width)
    {
        var (first, second) = HeadingFonts(look, lines, width);
        using var one = first;
        using var two = second;
        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.NoWrap;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var ink = new SolidBrush(look.P.Text);
        float y = at.Y;
        for (var i = 0; i < lines.Count; i++)
        {
            var font = i == 0 ? first : second;
            using var letters = new GraphicsPath(FillMode.Winding);
            letters.AddString(lines[i], font.FontFamily, (int)font.Style, font.Size, new PointF(at.X, y), format);
            g.FillPath(ink, letters);
            y += font.Height;
        }
        g.Restore(state);
    }

    /// <summary>The left card: its fade, its line, the mark and the name.</summary>
    public static void Paint(Graphics g, Look look, Rectangle card)
    {
        var p = look.P;
        if (card.Width <= 1 || card.Height <= 1) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Shapes.Rounded(new Rectangle(card.X, card.Y, card.Width - 1, card.Height - 1), look.S(8)))
        using (var fade = new LinearGradientBrush(new Point(card.X, card.Y), new Point(card.Right, card.Bottom), Corner(p), p.Card)
        {
            InterpolationColors = new ColorBlend { Colors = [Corner(p), p.Card, p.Card], Positions = [0f, 0.62f, 1f] },
        })
        using (var line = new Pen(p.Line))
        {
            g.FillPath(fade, path);
            g.DrawPath(line, path);
        }
        g.SmoothingMode = SmoothingMode.None;

        var pad = look.S(Pad);
        var mark = new Rectangle(card.X + pad, card.Y + pad, look.S(36), look.S(36));
        Mark.Draw(g, p, mark);
        TextRenderer.DrawText(g, "Viblyy", look.T.Subtitle, new Point(mark.Right + look.S(12), mark.Y + (mark.Height - look.T.Subtitle.Height) / 2), p.Text, TextFormatFlags.NoPadding);
    }
}

/// <summary>
/// What Viblyy does, happening: viblyy.com's demo (site/index.html, "demo window"), in the
/// card on the right of the sign-in and the welcome. A window with Claude in it over a
/// player. A question is typed and sent, and the music comes up; the answer is written a
/// word at a time while it plays; the answer is done and the music steps back; then the next
/// question. What it shows at a moment is <see cref="DemoLoop"/>'s, which the Mac's window
/// draws from too: the site's two questions and answers, word for word, at the site's pace.
///
/// The site is wide and lays the chat and the player side by side; the card is tall, so the
/// player stands under the chat. The site sets what is beside the bars in a second face;
/// the window has one (Segoe UI Variable), and keeps to it. Everything else is the site's:
/// the window's three dots and its address, Viblyy's icon in the corner with the dot that
/// says whether the music is up, the question's bubble, Claude's mark and name, the caret,
/// the three dots before the first word, the field with its button, and the player's cover,
/// nine bars and readout.
///
/// A clock of its own, which runs only while the card is on the screen. With Windows'
/// animations turned off it stands still at one moment, as the site does for someone who
/// has asked for less motion.
/// </summary>
internal sealed class DemoStage : Surface
{
    private const float Low = Prefs.DefaultDuckLevel / 100f;

    /// <summary>The moment drawn when nothing may move: an answer half written, the music up.</summary>
    private const double StillAt = 8400;

    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 33 };
    private readonly Stopwatch _run = new();

    /// <summary>For the screenshots: the moment to draw, in milliseconds from the start, standing still. Null in the app.</summary>
    public static double? Still { get; set; }

    public DemoStage(Look look) : base(look)
    {
        Radius = 8;
        AccessibleRole = AccessibleRole.Diagram;
        AccessibleName = "Demo: the music turns down when the answer is finished, and comes back when you send";
        _clock.Tick += (_, _) => Invalidate();
    }

    private double Now => Still ?? (SystemInformation.UIEffectsEnabled ? _run.Elapsed.TotalMilliseconds : StillAt);

    private void Run()
    {
        var on = Visible && IsHandleCreated && Still is null && SystemInformation.UIEffectsEnabled;
        if (on == _clock.Enabled) return;
        if (on)
        {
            _run.Restart();
            _clock.Start();
        }
        else
        {
            _clock.Stop();
            _run.Stop();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Run();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Run();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _clock.Dispose();
        base.Dispose(disposing);
    }

    private const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var S = L.S;
        int width = Width, height = Height;
        if (width < S(260) || height < S(300)) return;
        var ms = Now;
        var s = DemoLoop.At(ms);

        // The site's tokens in the window's palette. "Hush", the bars' colour while the music
        // is down, is the brand's ink towards the page.
        var music = Shapes.Mix(Shapes.Mix(p.BrandInk, p.Page, 0.4f), p.Ok, (float)s.Up);
        Font text = L.T.Caption, strong = L.T.CaptionStrong;
        using var rule = new Pen(p.Line);

        // ---- the window's own bar: three dots, the address, and Viblyy's icon with its dot
        var bar = S(40);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(p.Line2))
            for (var i = 0; i < 3; i++) g.FillEllipse(dot, S(20) + i * S(15) - S(9) / 2f, bar / 2f - S(9) / 2f, S(9), S(9));
        var addressWide = Math.Min(S(220), width - S(150));
        var address = new Rectangle((width - addressWide) / 2, S(8), addressWide, S(24));
        Shapes.Fill(g, address, S(7), p.Page, p.Line);
        var hostWide = TextRenderer.MeasureText(WindowText.DemoHost, text, Size.Empty, Plain).Width;
        var hostX = address.X + (address.Width - hostWide - S(15)) / 2;
        Lock(g, hostX, address.Y + (address.Height - S(11)) / 2, S(11), p.Text3);
        TextRenderer.DrawText(g, WindowText.DemoHost, text, new Point(hostX + S(15), address.Y + (address.Height - text.Height) / 2), p.Text3, Plain);
        var icon = new Rectangle(width - S(18) - S(22), (bar - S(22)) / 2, S(22), S(22));
        Mark.Draw(g, p, icon);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var around = new SolidBrush(p.Card))
            g.FillEllipse(around, icon.Right - 1 - S(6), icon.Bottom - 1 - S(6), S(12), S(12));
        using (var lamp = new SolidBrush(music))
            g.FillEllipse(lamp, icon.Right - 1 - S(4), icon.Bottom - 1 - S(4), S(8), S(8));
        g.SmoothingMode = SmoothingMode.None;
        g.DrawLine(rule, 1, bar - 1, width - 2, bar - 1);

        // ---- the chat. Its height is the taller turn's, so the player under it never moves.
        int side = S(20), gap = S(12);
        int answerWide = width - 2 * side - S(32), questionWide = (width - 2 * side) * 78 / 100 - S(26), typedWide = width - 2 * side - S(14) - S(46);
        int questionTall = 0, answerTall = 0, typedTall = 0;
        foreach (var (question, answer) in WindowText.DemoTurns)
        {
            questionTall = Math.Max(questionTall, Rich.Measure([new Run(question, text, p.Text)], questionWide).Height);
            answerTall = Math.Max(answerTall, Rich.Measure([new Run(answer, text, p.Text)], answerWide).Height);
            typedTall = Math.Max(typedTall, Rich.Measure([new Run(question, text, p.Text)], typedWide).Height);
        }
        var chatTall = S(14) + questionTall + S(16) + gap + S(20) + answerTall + gap + Math.Max(S(40), typedTall + S(20)) + S(14);
        var playerTop = Math.Min(bar + chatTall, height - S(150));
        using (var page = new SolidBrush(p.Page)) g.FillRectangle(page, 1, bar, width - 2, playerTop - bar);

        // What was asked: at the right, with one square corner towards the field it came from.
        Run[] asked = [new Run(s.Question, text, p.Text)];
        var askedSize = Rich.Measure(asked, questionWide);
        var bubble = new Rectangle(width - side - askedSize.Width - S(26), bar + S(14), askedSize.Width + S(26), askedSize.Height + S(16));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = Corners(bubble, S(14), S(14), S(4), S(14)))
        using (var raised = new SolidBrush(p.CardHover))
            g.FillPath(raised, shape);
        g.SmoothingMode = SmoothingMode.None;
        Rich.Draw(g, asked, questionWide, new Point(bubble.X + S(13), bubble.Y + S(8)));

        // Claude: its mark and name, then the dots before the first word, or the answer and its caret.
        var y = bubble.Bottom + gap;
        var badge = new Rectangle(side, y, S(22), S(22));
        Shapes.Fill(g, badge, S(7), p.Claude);
        TextRenderer.DrawText(g, "C", strong, badge, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | Plain);
        var x = side + S(32);
        TextRenderer.DrawText(g, WindowText.DemoWho, strong, new Point(x, y), p.Claude, Plain);
        y += S(20);
        if (s.Thinking)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (var i = 0; i < 3; i++)
                using (var dot = new SolidBrush(Shapes.Mix(p.Page, p.Text3, (float)DemoLoop.Dot(i, ms))))
                    g.FillEllipse(dot, x + i * S(12), y + S(8), S(7), S(7));
            g.SmoothingMode = SmoothingMode.None;
        }
        else
        {
            Run[] written = [new Run(s.Answer, text, p.Text)];
            Rich.Draw(g, written, answerWide, new Point(x, y));
            if (s.Caret && DemoLoop.CaretLit(ms))
            {
                Rich.Measure(written, answerWide, out var end);
                Shapes.Fill(g, new Rectangle(x + end.X + S(3), y + end.Y + (text.Height - S(14)) / 2, S(7), S(14)), S(2), p.Claude);
            }
        }

        // The field: what is being typed, or what it asks for, and its button, lit when there is something to send.
        var ready = s.Typed.Length > 0;
        Run[] typed = [new Run(ready ? s.Typed : WindowText.DemoReply, text, ready ? p.Text : p.Text3)];
        var typedSize = Rich.Measure(typed, typedWide);
        var fieldTall = Math.Max(S(40), typedSize.Height + S(20));
        var field = new Rectangle(side, playerTop - S(14) - fieldTall, width - 2 * side, fieldTall);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var edge = Shapes.Rounded(new Rectangle(field.X, field.Y, field.Width - 1, field.Height - 1), S(13)))
            g.DrawPath(rule, edge);
        g.SmoothingMode = SmoothingMode.None;
        Rich.Draw(g, typed, typedWide, new Point(field.X + S(14), field.Y + (field.Height - typedSize.Height) / 2));
        var send = new Rectangle(field.Right - S(6) - S(28), field.Y + (field.Height - S(28)) / 2, S(28), S(28));
        Shapes.Fill(g, send, S(9), ready ? p.Text : p.CardHover);
        Arrow(g, send, S(13), ready ? p.Page : p.Text3);

        // ---- the player: where it plays, what, the nine bars, and what Viblyy did
        g.DrawLine(rule, 1, playerTop, width - 2, playerTop);
        var top = playerTop + S(16);
        TextRenderer.DrawText(g, WindowText.DemoPlayer, text, new Point(side, top), p.Text3, Plain);
        top += text.Height + S(10);
        var cover = new Rectangle(side, top, S(44), S(44));
        Shapes.Fill(g, cover, S(10), p.Brand);
        Mark.DrawStroke(g, cover, S(32));
        TextRenderer.DrawText(g, WindowText.DemoTrack, L.T.BodyStrong, new Point(side + S(56), top + S(3)), p.Text, Plain);
        TextRenderer.DrawText(g, WindowText.DemoTrackKind, text, new Point(side + S(56), top + S(3) + L.T.BodyStrong.Height), p.Text3, Plain);
        top += S(44) + S(12);

        var volume = WindowText.Percent(s.Ducked ? Prefs.DefaultDuckLevel : 100);
        var readout = height - S(16) - L.T.BodyStrong.Height;
        TextRenderer.DrawText(g, s.Ducked ? WindowText.DemoDown : WindowText.DemoPlaying, L.T.Body, new Point(side, readout), p.Text2, Plain);
        var volumeWide = TextRenderer.MeasureText(volume, L.T.BodyStrong, Size.Empty, Plain).Width;
        TextRenderer.DrawText(g, volume, L.T.BodyStrong, new Point(width - side - volumeWide, readout), p.Text, Plain);

        var room = readout - S(12) - top;
        if (room < S(16)) return;
        const int bars = DemoLoop.Bars;
        var each = (width - 2 * side - (bars - 1) * S(6)) / (float)bars;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(music))
            for (var i = 0; i < bars; i++)
            {
                var tall = (float)DemoLoop.Bar(i, ms, s.Up, Low) * room;
                using var shape = Rounded(new RectangleF(side + i * (each + S(6)), top + room - tall, each, tall), Math.Min(S(6), tall / 2));
                g.FillPath(brush, shape);
            }
        g.SmoothingMode = SmoothingMode.None;
    }

    /// <summary>The address's padlock: a body and its shackle, on a square of 12.</summary>
    private static void Lock(Graphics g, int x, int y, int size, Color ink)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 12f, size / 12f);
        using (var body = PathData.Parse("M3.5 5h5a1.5 1.5 0 0 1 1.5 1.5v3a1.5 1.5 0 0 1 -1.5 1.5h-5a1.5 1.5 0 0 1 -1.5 -1.5v-3a1.5 1.5 0 0 1 1.5 -1.5z"))
        using (var fill = new SolidBrush(ink))
            g.FillPath(fill, body);
        using (var shackle = PathData.Parse("M4 5V3.6a2 2 0 0 1 4 0V5"))
        using (var pen = new Pen(ink, 1.3f))
            g.DrawPath(pen, shackle);
        g.Restore(state);
    }

    /// <summary>The send button's arrow, on the site's square of 14.</summary>
    private static void Arrow(Graphics g, Rectangle box, int size, Color ink)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TranslateTransform(box.X + (box.Width - size) / 2f, box.Y + (box.Height - size) / 2f);
        g.ScaleTransform(size / 14f, size / 14f);
        using (var arrow = PathData.Parse("M7 12V2 M2.5 6.5L7 2l4.5 4.5"))
        using (var pen = new Pen(ink, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawPath(pen, arrow);
        g.Restore(state);
    }

    /// <summary>A box with a radius of its own at each corner, from the top left round by the right.</summary>
    private static GraphicsPath Corners(Rectangle r, int topLeft, int topRight, int bottomRight, int bottomLeft)
    {
        var path = new GraphicsPath();
        void Corner(int x, int y, int radius, float from)
        {
            if (radius <= 0) path.AddLine(x, y, x, y);
            else path.AddArc(x, y, radius * 2, radius * 2, from, 90);
        }
        Corner(r.X, r.Y, topLeft, 180);
        Corner(r.Right - topRight * 2, r.Y, topRight, 270);
        Corner(r.Right - bottomRight * 2, r.Bottom - bottomRight * 2, bottomRight, 0);
        Corner(r.X, r.Bottom - bottomLeft * 2, bottomLeft, 90);
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
