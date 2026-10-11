using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;

namespace Viblyy.Mac.Ui;

/// <summary>
/// Viblyy's mark, drawn and not loaded: the plate and the one stroke of tools/vibly.svg, the
/// volume curve itself — level, a rise, a dip below where it started, and level again.
/// </summary>
public sealed class Mark : Control
{
    internal static readonly Geometry Stroke =
        Geometry.Parse("M13 64L20 64C30 64 30 43 40 43C55 43 55 85 70 85C81 85 81 64 92 64L115 64");

    /// <summary>The stroke's colour in the icon, on its plate in either theme.</summary>
    internal static readonly Color Cream = Color.FromRgb(0xF5, 0xF4, 0xEF);

    private readonly Palette _p;

    public Mark(Palette p, double size)
    {
        _p = p;
        Width = Height = size;
        Avalonia.Automation.AutomationProperties.SetName(this, "Viblyy");
    }

    public override void Render(DrawingContext g) => Draw(g, _p, new Rect(Bounds.Size));

    /// <summary>The mark in a square of any size.</summary>
    internal static void Draw(DrawingContext g, Palette p, Rect at)
    {
        var k = at.Width / 128;
        using var placed = g.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(at.X, at.Y));
        g.DrawRectangle(new SolidColorBrush(p.Brand), new Pen(new SolidColorBrush(p.BrandEdge), 1 / k), new Rect(0, 0, 128, 128), 28, 28);
        g.DrawGeometry(null, new Pen(new SolidColorBrush(Cream), 10, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Stroke);
    }
}

/// <summary>
/// What Viblyy does, happening: viblyy.com's demo (site/index.html, "demo window"), in the
/// card on the right of the sign-in and the welcome, where there is nothing of the person's
/// own to show yet. A window with Claude in it over a player. A question is typed and sent,
/// and the music comes up; the answer is written a word at a time while it plays; the answer
/// is done and the music steps back; then the next question. Two questions and their
/// answers take turns, the site's own, word for word (<see cref="WindowText.DemoTurns"/>),
/// at the site's own pace.
///
/// The site is wide and lays the chat and the player side by side; the card is tall, so the
/// player stands under the chat. Everything else is the site's: the window's three dots and
/// its address, Viblyy's icon in the corner with the dot that says whether the music is up,
/// the question's bubble, Claude's mark and name, the caret, the three dots before the
/// first word, the field with its button, and the player's cover, nine bars and readout.
///
/// Drawn, with a clock of its own that runs only while it is on the screen. What is shown
/// is a matter of the time alone (<see cref="At"/>), so a moment of it can be drawn still.
/// </summary>
public sealed class DemoStage : Control
{
    // The site's pace, in milliseconds: the first look, a letter of the question, the pause
    // before it is sent, the dots before the first word, a word of the answer (the site
    // draws 62 to 102 by lot; this is the middle), the pause before the music steps back,
    // and the reading.
    private const double Hold = 2600, PerLetter = 34, BeforeSend = 450, Thinking = 1100, PerWord = 82, BeforeDown = 350, Reading = 3800;
    // The music's way up or down, and how often a bar takes a new height.
    private const double FadeMs = 1100, BarMs = 210;
    private const double Low = Prefs.DefaultDuckLevel / 100.0;
    private const int Bars = 9;

    private static readonly (string Question, string Answer)[] Turns = WindowText.DemoTurns;
    private static readonly FontFamily Mono = new("Cascadia Mono, SF Mono, Menlo, Consolas, monospace");
    private static readonly Geometry Arrow = Geometry.Parse("M7 12V2M2.5 6.5L7 2l4.5 4.5");
    private static readonly Geometry Shackle = Geometry.Parse("M4 5V3.6a2 2 0 0 1 4 0V5");
    // The mark's stroke as the site's cover has it: the icon's, on a strip 128 by 60.
    private static readonly Geometry CoverStroke =
        Geometry.Parse("M13 30L20 30C30 30 30 9 40 9C55 9 55 51 70 51C81 51 81 30 92 30L115 30");

    private readonly Palette _p;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _run = new();

    /// <summary>For the screenshots: the moment to draw, in milliseconds from the start, standing still. Null in the app.</summary>
    public static double? Still { get; set; }

    public DemoStage(Palette p)
    {
        _p = p;
        MinHeight = 320;
        Avalonia.Automation.AutomationProperties.SetName(this, "Demo: the music turns down when the answer is finished, and comes back when you send");
        _clock.Tick += (_, _) => InvalidateVisual();
        AttachedToVisualTree += (_, _) =>
        {
            if (Still is not null) return;
            _run.Restart();
            _clock.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _clock.Stop();
            _run.Stop();
        };
    }

    /// <summary>What the window shows at a moment: the question sent, the answer as far as it is written, what is typed, and the music.</summary>
    /// <param name="Up">0 while the music is down and 1 while it is up, between them on its way.</param>
    /// <param name="Ducked">What the readout says, which changes at once, as the site's does.</param>
    private readonly record struct Scene(string Question, string Answer, bool Thinking, bool Caret, string Typed, double Up, bool Ducked);

    private static double Length(int turn) =>
        Turns[turn].Question.Length * PerLetter + BeforeSend + Thinking + Turns[turn].Answer.Split(' ').Length * PerWord + BeforeDown + Reading;

    /// <summary>
    /// The site's loop as a matter of the time alone. It opens as the site does, on the
    /// first answer read and the music down; then the turns follow each other for good.
    /// </summary>
    private static Scene At(double ms)
    {
        if (ms < Hold) return new(Turns[0].Question, Turns[0].Answer, false, false, "", 0, true);
        var v = (ms - Hold) % Enumerable.Range(0, Turns.Length).Sum(Length);
        var turn = 1 % Turns.Length;
        while (v >= Length(turn))
        {
            v -= Length(turn);
            turn = (turn + 1) % Turns.Length;
        }
        var before = Turns[(turn + Turns.Length - 1) % Turns.Length];
        var (question, answer) = Turns[turn];

        // Typed while the answer before it is still up and the music still down.
        var sendAt = question.Length * PerLetter + BeforeSend;
        if (v < sendAt)
            return new(before.Question, before.Answer, false, false, question[..Math.Min(question.Length, (int)(v / PerLetter) + 1)], 0, true);

        var words = answer.Split(' ');
        double writeAt = sendAt + Thinking, doneAt = writeAt + words.Length * PerWord, downAt = doneAt + BeforeDown;
        var up = v < downAt ? Ease((v - sendAt) / FadeMs) : 1 - Ease((v - downAt) / FadeMs);
        if (v < writeAt) return new(question, "", true, false, "", up, false);
        if (v < doneAt)
            return new(question, string.Join(' ', words, 0, Math.Min(words.Length, (int)((v - writeAt) / PerWord) + 1)), false, true, "", up, false);
        return new(question, answer, false, false, "", up, v >= downAt);
    }

    /// <summary>Slow, fast, slow: the site's curve for the bars on their way up or down.</summary>
    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    /// <summary>A number from 0 to 1 that is the same every time for the same bar and beat: the site draws by lot, a picture has to be drawn twice alike.</summary>
    private static double Lot(int bar, int beat)
    {
        unchecked
        {
            var h = (uint)(bar * 374761393 + beat * 668265263);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (double)0x1000000;
        }
    }

    private static TextLayout Lay(string text, double size, Color ink, double width = double.PositiveInfinity, double line = double.NaN, bool strong = false, bool mono = false) => new(
        text, new Typeface(mono ? Mono : FontFamily.Default, FontStyle.Normal, strong ? FontWeight.SemiBold : FontWeight.Normal),
        size, new SolidColorBrush(ink), TextAlignment.Left, TextWrapping.Wrap, maxWidth: width, lineHeight: line);

    public override void Render(DrawingContext g)
    {
        var p = _p;
        double width = Bounds.Width, height = Bounds.Height;
        if (width < 260 || height < 300) return;
        var ms = Still ?? _run.Elapsed.TotalMilliseconds;
        var s = At(ms);

        // The site's tokens in the window's palette: its page, its two surfaces, its lines.
        // "Hush", the bars' colour while the music is down, is the brand's ink towards the page.
        var page = new SolidColorBrush(p.Page);
        var surface = new SolidColorBrush(p.Card);
        var raised = new SolidColorBrush(p.CardHover);
        var rule = new Pen(new SolidColorBrush(p.Line));
        var music = new SolidColorBrush(Palette.Mix(Palette.Mix(p.BrandInk, p.Page, 0.4), p.Ok, s.Up));

        // ---- the window's own bar: three dots, the address, and Viblyy's icon with its dot
        const double bar = 40;
        g.FillRectangle(surface, new Rect(0, 0, width, bar));
        for (var i = 0; i < 3; i++) g.DrawEllipse(new SolidColorBrush(p.Line2), null, new Point(20 + i * 15, bar / 2), 4.5, 4.5);
        var host = Lay(WindowText.DemoHost, 12, p.Text3);
        var address = new Rect((width - Math.Min(220, width - 150)) / 2, 8, Math.Min(220, width - 150), 24);
        g.DrawRectangle(page, rule, address, 7, 7);
        var hostX = address.X + (address.Width - host.Width - 15) / 2;
        using (g.PushTransform(Matrix.CreateScale(0.85, 0.85) * Matrix.CreateTranslation(hostX, address.Y + 6.5)))
        {
            g.DrawRectangle(new SolidColorBrush(p.Text3), null, new Rect(2, 5, 8, 6), 1.5, 1.5);
            g.DrawGeometry(null, new Pen(new SolidColorBrush(p.Text3), 1.3), Shackle);
        }
        host.Draw(g, new Point(hostX + 15, address.Y + (address.Height - host.Height) / 2));
        var icon = new Rect(width - 18 - 22, (bar - 22) / 2, 22, 22);
        Mark.Draw(g, p, icon);
        g.DrawEllipse(surface, null, new Point(icon.Right - 1, icon.Bottom - 1), 6, 6);
        g.DrawEllipse(music, null, new Point(icon.Right - 1, icon.Bottom - 1), 4, 4);
        g.DrawLine(rule, new Point(0, bar - 0.5), new Point(width, bar - 0.5));

        // ---- the chat. Its height is the taller turn's, so the player under it never moves.
        const double side = 20, gap = 12, size = 13, line = 19;
        double answerWidth = width - 2 * side - 32, questionWidth = (width - 2 * side) * 0.78 - 26, typedWidth = width - 2 * side - 14 - 46;
        double questionTall = 0, answerTall = 0, typedTall = 0;
        foreach (var (question, answer) in Turns)
        {
            questionTall = Math.Max(questionTall, Lay(question, size, p.Text, questionWidth, 18).Height);
            answerTall = Math.Max(answerTall, Lay(answer, size, p.Text, answerWidth, line).Height);
            typedTall = Math.Max(typedTall, Lay(question, size, p.Text, typedWidth, 18).Height);
        }
        var chatTall = 14 + questionTall + 16 + gap + 20 + answerTall + gap + Math.Max(40, typedTall + 20) + 14;
        var playerTop = Math.Min(bar + chatTall, height - 150);
        g.FillRectangle(page, new Rect(0, bar, width, playerTop - bar));
        using (g.PushClip(new Rect(0, bar, width, playerTop - bar)))
        {
            // What was asked: at the right, with one square corner towards the field it came from.
            var asked = Lay(s.Question, size, p.Text, questionWidth, 18);
            var bubble = new Rect(width - side - asked.Width - 26, bar + 14, asked.Width + 26, asked.Height + 16);
            g.DrawRectangle(raised, null, new RoundedRect(bubble, new CornerRadius(14, 14, 4, 14)));
            asked.Draw(g, new Point(bubble.X + 13, bubble.Y + 8));

            // Claude: its mark and name, then the dots before the first word, or the answer and its caret.
            var y = bubble.Bottom + gap;
            g.DrawRectangle(new SolidColorBrush(p.Claude), null, new Rect(side, y, 22, 22), 7, 7);
            var letter = Lay("C", 11, Colors.White, strong: true);
            letter.Draw(g, new Point(side + (22 - letter.Width) / 2, y + (22 - letter.Height) / 2));
            var x = side + 32;
            Lay(WindowText.DemoWho, 12, p.Claude, strong: true).Draw(g, new Point(x, y));
            y += 20;
            if (s.Thinking)
            {
                for (var i = 0; i < 3; i++)
                {
                    var beat = (ms / 1000 - i * 0.15) % 1;
                    var lit = 0.4 + 0.6 * (1 - Math.Abs(2 * (beat < 0 ? beat + 1 : beat) - 1));
                    using (g.PushOpacity(lit)) g.DrawEllipse(new SolidColorBrush(p.Text3), null, new Point(x + 3.5 + i * 12, y + 11), 3.5, 3.5);
                }
            }
            else
            {
                var written = Lay(s.Answer, size, p.Text, answerWidth, line);
                written.Draw(g, new Point(x, y));
                if (s.Caret && ms % 900 < 450)
                {
                    var end = written.HitTestTextPosition(s.Answer.Length);
                    g.DrawRectangle(new SolidColorBrush(p.Claude), null, new Rect(x + end.X + 3, y + end.Y + (end.Height - 14) / 2, 7, 14), 2, 2);
                }
            }

            // The field: what is being typed, or what it asks for, and its button, lit when there is something to send.
            var ready = s.Typed.Length > 0;
            var typed = Lay(ready ? s.Typed : WindowText.DemoReply, size, ready ? p.Text : p.Text3, typedWidth, 18);
            var fieldTall = Math.Max(40, typed.Height + 20);
            var field = new Rect(side + 0.5, playerTop - 14 - fieldTall + 0.5, width - 2 * side - 1, fieldTall - 1);
            g.DrawRectangle(null, rule, field, 13, 13);
            typed.Draw(g, new Point(field.X + 14, field.Y + (field.Height - typed.Height) / 2));
            var send = new Rect(field.Right - 6 - 28, field.Y + (field.Height - 28) / 2, 28, 28);
            g.DrawRectangle(ready ? new SolidColorBrush(p.Text) : raised, null, send, 9, 9);
            using (g.PushTransform(Matrix.CreateScale(0.9, 0.9) * Matrix.CreateTranslation(send.X + 7.7, send.Y + 7.7)))
                g.DrawGeometry(null, new Pen(new SolidColorBrush(ready ? p.Page : p.Text3), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Arrow);
        }

        // ---- the player: where it plays, what, the nine bars, and what Viblyy did
        g.FillRectangle(surface, new Rect(0, playerTop, width, height - playerTop));
        g.DrawLine(rule, new Point(0, playerTop + 0.5), new Point(width, playerTop + 0.5));
        var top = playerTop + 16;
        var source = Lay(WindowText.DemoPlayer, 11, p.Text3, mono: true);
        source.Draw(g, new Point(side, top));
        top += source.Height + 10;
        g.DrawRectangle(new SolidColorBrush(p.Brand), null, new Rect(side, top, 44, 44), 10, 10);
        using (g.PushTransform(Matrix.CreateScale(0.25, 0.25) * Matrix.CreateTranslation(side + 6, top + 14.5)))
            g.DrawGeometry(null, new Pen(new SolidColorBrush(Mark.Cream), 11, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), CoverStroke);
        Lay(WindowText.DemoTrack, 14, p.Text, strong: true).Draw(g, new Point(side + 56, top + 3));
        Lay(WindowText.DemoTrackKind, 12, p.Text3).Draw(g, new Point(side + 56, top + 24));
        top += 44 + 12;

        var state = Lay(s.Ducked ? WindowText.DemoDown : WindowText.DemoPlaying, 13, p.Text2);
        var volume = Lay(WindowText.Percent(s.Ducked ? Prefs.DefaultDuckLevel : 100), 14, p.Text, strong: true, mono: true);
        var readout = height - 16 - Math.Max(state.Height, volume.Height);
        state.Draw(g, new Point(side, readout + (volume.Height - state.Height) / 2));
        volume.Draw(g, new Point(width - side - volume.Width, readout));

        // The bars: a new height each by lot five times a second while the music plays, and
        // low and nearly still while it is down.
        var room = readout - 12 - top;
        if (room < 16) return;
        var beatNow = (int)(ms / BarMs);
        var toNext = 1 - Math.Pow(1 - (ms - beatNow * BarMs) / BarMs, 3);
        var level = Low + (1 - Low) * s.Up;
        double each = (width - 2 * side - (Bars - 1) * 6) / Bars;
        for (var i = 0; i < Bars; i++)
        {
            double was = 0.35 + Lot(i, beatNow - 1) * 0.65, now = 0.35 + Lot(i, beatNow) * 0.65;
            var wobble = was + (now - was) * toNext;
            var tall = Math.Max(0.04, level * (0.55 + wobble * 0.45 + (wobble - 0.55 - wobble * 0.45) * s.Up)) * room;
            g.DrawRectangle(music, null, new Rect(side + i * (each + 6), top + room - tall, each, tall), Math.Min(6, tall / 2), Math.Min(6, tall / 2));
        }
    }
}
