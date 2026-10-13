using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// The left half of the Now page, one card from top to bottom: what is playing, with its
/// cover; how loud it is; whether the music is down and for whom; its level over the last
/// fifteen minutes; and today's three numbers as its foot.
///
/// The card moves with the music. A duck and a restore are fades, so the level, the dot at
/// the end of the curve and the card's colour take the same eight tenths of a second to get
/// there: green while the music plays, the brand's lavender while it is down. The bars on
/// the cover move only while something is heard playing (<see cref="WindowState.Playing"/>);
/// with Windows' animations turned off nothing moves and every change is drawn at once.
/// </summary>
internal sealed class HeroCard : Surface
{
    private const int FadeMs = 800;

    private readonly FluentButton _back;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 33 };

    private WindowState? _state;
    private MusicMode _mode;
    private int _duckLevel = Prefs.DefaultDuckLevel;

    // 0 while the music is up and 1 while it is down, and on its way between them during a fade.
    private float _down, _from, _to;
    private long _fadeStart;
    private bool _fading, _shown;

    private Rectangle _art;

    public HeroCard(Look look, FluentButton back) : base(look)
    {
        _back = back;
        Controls.Add(back);
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = "Music";
        _clock.Tick += (_, _) => Step();
    }

    public void Show(WindowState state)
    {
        _state = state;
        _mode = Prefs.ReadMode();
        _duckLevel = Prefs.ReadDuckLevel();

        var to = Down(state) ? 1f : 0f;
        if (!_shown || !SystemInformation.UIEffectsEnabled)
        {
            // The first look, or no animations: where the music is, not a fade towards it.
            _shown = true;
            _fading = false;
            _down = _to = to;
        }
        else if (to != _to)
        {
            _from = _down;
            _to = to;
            _fadeStart = Environment.TickCount64;
            _fading = true;
        }
        KeepTime();
        PerformLayout();
        Invalidate();
    }

    /// <summary>The least the card needs: everything above the curve, the curve at its lowest, and the foot.</summary>
    public int Least => L.S(24 + 72 + 20) + MidHeight(L.S(240)) + L.S(12 + 120) + AxisHeight + FootHeight;

    private bool Beats => SystemInformation.UIEffectsEnabled && _state is { Playing: not null } s && !s.View.IsPaused(s.Now);

    private void KeepTime() => _clock.Enabled = Visible && (_fading || Beats);

    private void Step()
    {
        if (_fading)
        {
            var p = Math.Clamp((Environment.TickCount64 - _fadeStart) / (float)FadeMs, 0f, 1f);
            _down = _from + (_to - _from) * (1 - MathF.Pow(1 - p, 3));
            if (p >= 1) _fading = false;
            Invalidate();
        }
        else if (Beats) Invalidate(_art);
        else _clock.Stop();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        KeepTime();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _clock.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// Whether the music the card names is down. Not for a browser out of reach: an answer
    /// has landed, and that music plays on at its own volume.
    /// </summary>
    private static bool Down(WindowState state) => state.View.Ducked && state.Player is not { OutOfReach: true };

    /// <summary>The colour of the moment: green while the music plays, lavender while it is down.</summary>
    private Color Ink => Shapes.Mix(L.P.Ok, L.P.BrandInk, _down);

    /// <summary>How loud the music is now, 0 to 1, with the fade on its way.</summary>
    private float Loudness => 1 - _down * (1 - (_mode == MusicMode.Pause ? 0 : _duckLevel) / 100f);

    private IReadOnlyList<Run> WhyRuns()
    {
        var runs = new List<Run>();
        if (_state is not { } s) return runs;
        var why = WindowText.WhyShort(s.View, s.Now);
        if (why.Bold is { } bold) runs.Add(new Run(bold, L.T.BodyStrong, L.P.Text));
        if (why.Rest.Length > 0) runs.Add(new Run(why.Rest, L.T.Body, L.P.Text2));
        return runs;
    }

    private int MidWidth => Width - L.S(48) - (_back.Visible ? _back.Natural.Width + L.S(16) : 0);

    /// <summary>
    /// The shortcut, under the button it stands for. Not under "Resume": pressed while paused
    /// the keys change nothing. Not when another app holds them.
    /// </summary>
    private string? Keys => _back.Visible && _state is { Hotkey: { } keys } s && !s.View.IsPaused(s.Now) ? keys : null;

    /// <summary>The button and the line its keys take, whether or not they show: the curve must not move when they do.</summary>
    private int BackHeight => _back.Natural.Height + (_state?.Hotkey is null ? 0 : L.S(4) + L.T.Caption.Height);

    private int MidHeight(int width)
    {
        var runs = WhyRuns();
        var text = L.T.Subtitle.Height + (runs.Count == 0 ? 0 : L.S(2) + Rich.Measure(runs, Math.Max(L.S(80), width)).Height);
        return Math.Max(text, BackHeight);
    }

    private int MidTop => L.S(24 + 72 + 20);

    private int AxisHeight => L.S(8) + L.T.Caption.Height + L.S(12);

    private int FootHeight => 1 + L.S(16) + L.T.Subtitle.Height + L.T.Caption.Height + L.S(16);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = _back.Natural;
        var mid = MidHeight(MidWidth);
        _back.Bounds = new Rectangle(Width - L.S(24) - size.Width, MidTop + (mid - BackHeight) / 2, size.Width, size.Height);
        Tint();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (Width < L.S(40) || Height < L.S(40)) return;

        // The moment's colour, faintly, from the corner where the cover is.
        var g = e.Graphics;
        var ink = Ink;
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var card = Shapes.Rounded(new Rectangle(1, 1, Width - 3, Height - 3), L.S(Radius)))
        using (var glow = new GraphicsPath())
        {
            float rw = Width * 0.9f, rh = Height * 1.1f;
            glow.AddEllipse(-rw, -rh, rw * 2, rh * 2);
            using var brush = new PathGradientBrush(glow)
            {
                CenterPoint = new PointF(0, 0),
                CenterColor = Color.FromArgb(L.P.IsDark ? 44 : 30, ink),
                SurroundColors = [Color.FromArgb(0, ink)],
            };
            g.SetClip(card);
            g.FillPath(brush, glow);
        }
        g.Restore(saved);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_state is not { } state) return;
        var p = L.P;
        var g = e.Graphics;
        var v = state.View;
        var pad = L.S(24);
        var ink = Ink;
        var player = state.Player;

        // The cover, or the box that stands in for one.
        _art = new Rectangle(pad, pad, L.S(72), L.S(72));
        DrawArt(g, player);

        // How loud, on the right: the number is the fade's own.
        var percent = (int)Math.Round(Loudness * 100);
        var down = Down(state);
        var level = down && _mode == MusicMode.Pause && !_fading
            ? WindowText.Level(true, _mode, _duckLevel)
            : WindowText.Percent(percent);
        var suffix = player is { OutOfReach: true } ? WindowText.NotLinked(player.Name) : WindowText.LevelSuffix(down, _mode);
        var levelW = TextRenderer.MeasureText(level, L.T.TitleLarge, Size.Empty, TextFormatFlags.NoPadding).Width;
        var levelX = Width - pad - levelW;
        TextRenderer.DrawText(g, level, L.T.TitleLarge, new Point(levelX, pad), ink, TextFormatFlags.NoPadding);
        if (suffix.Length > 0)
        {
            var sw = TextRenderer.MeasureText(suffix, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, suffix, L.T.Caption, new Point(Width - pad - sw, pad + L.T.TitleLarge.Height), p.Text3, TextFormatFlags.NoPadding);
        }

        // What is playing: the track when the player names one, then the player itself.
        string title;
        string? artist = null, source = null;
        Image? sourceIcon = null;
        if (player is { Title: { } named } && named.Trim().Length > 0)
        {
            title = named;
            if (player.Artist is { } by && by.Trim().Length > 0) artist = by;
            source = player.Name;
            sourceIcon = player.Icon;
        }
        else title = player?.Name ?? state.Playing ?? WindowText.NoMusic;
        var textX = _art.Right + L.S(16);
        var textW = Math.Max(L.S(40), levelX - L.S(16) - textX);
        var linesH = L.T.Subtitle.Height + (artist is null ? 0 : L.T.Body.Height) + (source is null ? 0 : L.S(4) + L.S(16));
        var y = _art.Y + (_art.Height - linesH) / 2;
        const TextFormatFlags oneLine = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, title, L.T.Subtitle, new Rectangle(textX, y, textW, L.T.Subtitle.Height), p.Text, oneLine);
        y += L.T.Subtitle.Height;
        if (artist is not null)
        {
            TextRenderer.DrawText(g, artist, L.T.Body, new Rectangle(textX, y, textW, L.T.Body.Height), p.Text2, oneLine);
            y += L.T.Body.Height;
        }
        if (source is not null)
        {
            y += L.S(4);
            var nameX = textX;
            if (sourceIcon is not null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(sourceIcon, new Rectangle(textX, y, L.S(16), L.S(16)));
                nameX += L.S(16 + 6);
            }
            TextRenderer.DrawText(g, source, L.T.Caption, new Rectangle(nameX, y + (L.S(16) - L.T.Caption.Height) / 2, textW - (nameX - textX), L.T.Caption.Height), p.Text3, oneLine);
        }

        // The state and who it is about.
        var midTop = MidTop;
        var midW = MidWidth;
        // "Music down" over a browser that plays on would be the card contradicting itself.
        var heading = v.Ducked && !down && !v.IsPaused(state.Now) ? WindowText.NotTurnedDown : WindowText.Title(v, state.Now);
        TextRenderer.DrawText(g, heading, L.T.Subtitle, new Point(pad, midTop), p.Text, TextFormatFlags.NoPadding);
        var since = !v.IsPaused(state.Now) && down && v.DuckedSince is { } at ? WindowText.Since(state.Now - at) : null;
        if (since is not null)
        {
            var hw = TextRenderer.MeasureText(heading, L.T.Subtitle, Size.Empty, TextFormatFlags.NoPadding).Width;
            // On the heading's baseline, not its top.
            var baseline = midTop + (int)(L.T.Subtitle.Height * 0.78f) - (int)(L.T.Caption.Height * 0.78f);
            TextRenderer.DrawText(g, since, L.T.Caption, new Point(pad + hw + L.S(8), baseline), p.Text3, TextFormatFlags.NoPadding);
        }
        var runs = WhyRuns();
        if (runs.Count > 0) Rich.Draw(g, runs, Math.Max(L.S(80), midW), new Point(pad, midTop + L.T.Subtitle.Height + L.S(2)));
        if (Keys is { } keys)
        {
            var kw = TextRenderer.MeasureText(keys, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, keys, L.T.Caption, new Point(_back.Left + (_back.Width - kw) / 2, _back.Bottom + L.S(4)), p.Text3, TextFormatFlags.NoPadding);
        }
        AccessibleDescription = $"{title}. {level} {suffix}. {heading} {since} {string.Concat(runs.Select(r => r.Text))} {Keys}";

        // The curve takes what is left between the sentence and the foot.
        var footTop = Height - FootHeight;
        var axisTop = footTop - AxisHeight;
        var plotTop = midTop + MidHeight(midW) + L.S(12);
        var plot = new Rectangle(pad, plotTop, Width - pad * 2, axisTop - plotTop);
        if (plot.Width > L.S(40) && plot.Height > L.S(60)) DrawCurve(g, plot, state, ink);

        var axisY = axisTop + L.S(8);
        TextRenderer.DrawText(g, "15 min ago", L.T.Caption, new Point(pad, axisY), p.Text3, TextFormatFlags.NoPadding);
        var nowW = TextRenderer.MeasureText("now", L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, "now", L.T.Caption, new Point(Width - pad - nowW, axisY), p.Text3, TextFormatFlags.NoPadding);

        DrawFoot(g, footTop, state);
    }

    private void DrawArt(Graphics g, PlayerInfo? player)
    {
        var p = L.P;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = Shapes.Rounded(new Rectangle(_art.X, _art.Y, _art.Width - 1, _art.Height - 1), L.S(8)))
        {
            var saved = g.Save();
            g.SetClip(shape);
            if (player?.Cover is { } cover && cover.Width > 0 && cover.Height > 0)
            {
                // The middle square of the picture, whatever shape the player sent.
                var side = Math.Min(cover.Width, cover.Height);
                var middle = new Rectangle((cover.Width - side) / 2, (cover.Height - side) / 2, side, side);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(cover, _art, middle, GraphicsUnit.Pixel);
                // A shade at the foot, so the bars read on a light cover too.
                var shade = new Rectangle(_art.X, _art.Bottom - L.S(32), _art.Width, L.S(32));
                using var dim = new LinearGradientBrush(new Rectangle(shade.X, shade.Y - 1, shade.Width, shade.Height + 2),
                    Color.FromArgb(0, Color.Black), Color.FromArgb(150, Color.Black), LinearGradientMode.Vertical);
                g.FillRectangle(dim, shade);
            }
            else
            {
                using var fill = new LinearGradientBrush(Rectangle.Inflate(_art, 1, 1), p.BrandEdge, Shapes.Mix(p.Brand, p.Claude, 0.55f), 45f);
                g.FillRectangle(fill, _art);
                // No cover: the program's own icon, or the tab's, as the window has always shown it.
                var box = new Rectangle(_art.X + (_art.Width - L.S(28)) / 2, _art.Y + L.S(12), L.S(28), L.S(28));
                if (player?.Icon is { } icon)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(icon, box);
                }
                else Shapes.Glyph(g, Glyph.Music, L.T.Icons, p.OnBrand, box);
            }

            if (Beats)
            {
                // Four bars at the foot of the cover, as tall as the music is loud.
                var area = new Rectangle(_art.X + L.S(10), _art.Bottom - L.S(8 + 16), _art.Width - L.S(20), L.S(16));
                var gap = L.S(3);
                var w = (area.Width - gap * 3) / 4f;
                var t = Environment.TickCount64 / 1000.0;
                using var bar = new SolidBrush(Color.FromArgb(235, p.OnBrand));
                for (var i = 0; i < 4; i++)
                {
                    var beat = 0.5 + 0.5 * Math.Sin(t * (5.1 + i * 1.7) + i * 2.1);
                    var h = (float)(area.Height * (0.2 + 0.8 * beat) * (0.3 + 0.7 * Loudness));
                    g.FillRectangle(bar, area.X + i * (w + gap), area.Bottom - h, w, h);
                }
            }
            g.Restore(saved);
        }
        g.SmoothingMode = SmoothingMode.None;
    }

    /// <summary>
    /// The level over the last fifteen minutes: each dip is an answer, named after the session
    /// that gave it; the dot is now, and during a fade it is on its way.
    /// </summary>
    private void DrawCurve(Graphics g, Rectangle plot, WindowState state, Color ink)
    {
        var p = L.P;
        var dips = state.Dips;
        var now = state.Now;
        float yFull = plot.Y + L.S(8), yLow = plot.Bottom - L.S(30), yBottom = plot.Bottom;
        var right = plot.Right - L.S(8);

        using (var grid = new Pen(p.Grid) { DashPattern = [2f, 4f] })
        {
            g.DrawLine(grid, plot.X, yFull, plot.Right, yFull);
            g.DrawLine(grid, plot.X, yLow, plot.Right, yLow);
        }

        var from = now - LevelHistory.Window;
        var span = (float)LevelHistory.Window.TotalSeconds;
        var ramp = L.S(6);
        float X(DateTimeOffset t) => plot.X + (float)Math.Clamp((t - from).TotalSeconds / span, 0, 1) * (right - plot.X);

        // From `tail` on, the points stand at the level the music is on its way to.
        var points = new List<PointF> { new(plot.X, yFull) };
        var tail = -1;
        foreach (var d in dips)
        {
            var x0 = X(d.Start);
            var x1 = d.End is { } end ? X(end) : X(now);
            // A dip narrower than its two ramps would draw a line that crosses itself.
            var r = Math.Min(ramp, Math.Max(0, (x1 - x0) / 2));
            if (d.Start > from) { points.Add(new PointF(x0, yFull)); points.Add(new PointF(x0 + r, yLow)); }
            else points[^1] = new PointF(plot.X, yLow);
            if (d.End is not null)
            {
                points.Add(new PointF(x1 - r, yLow));
                points.Add(new PointF(x1, yFull));
                tail = points.Count - 1;
            }
            else
            {
                tail = points.Count - 1;
                points.Add(new PointF(x1, yLow));
            }
        }
        var nowX = X(now);
        if (points[^1].X < nowX) points.Add(new PointF(nowX, points[^1].Y));

        var dotY = yFull + (yLow - yFull) * _down;
        if (_fading && tail >= 0)
            for (var i = tail; i < points.Count; i++) points[i] = new PointF(points[i].X, dotY);
        else dotY = points[^1].Y;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var fill = new GraphicsPath())
        {
            fill.AddLines(points.ToArray());
            fill.AddLine(points[^1].X, points[^1].Y, points[^1].X, yBottom);
            fill.AddLine(points[^1].X, yBottom, plot.X, yBottom);
            fill.CloseFigure();
            using var brush = new LinearGradientBrush(new RectangleF(plot.X, yFull - 2, plot.Width, yBottom - yFull + 4),
                Color.FromArgb(p.IsDark ? 70 : 46, ink), Color.FromArgb(0, ink), LinearGradientMode.Vertical);
            g.FillPath(brush, fill);
        }
        using (var pen = new Pen(ink, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points.ToArray());
        using (var halo = new SolidBrush(Color.FromArgb(60, ink)))
        {
            var d = L.S(16);
            g.FillEllipse(halo, nowX - d / 2f, dotY - d / 2f, d, d);
        }
        using (var dot = new SolidBrush(p.Text))
        {
            var d = L.S(8);
            g.FillEllipse(dot, nowX - d / 2f, dotY - d / 2f, d, d);
        }
        g.SmoothingMode = SmoothingMode.None;

        // Each dip is named after who answered, centred under it. A name may be wider than its
        // dip; it is left out only where it would run into the name before it or off the plot.
        var free = (float)plot.X;
        foreach (var d in dips)
        {
            var x0 = Math.Max(X(d.Start), plot.X);
            var x1 = d.End is { } end ? X(end) : X(now);
            var tw = TextRenderer.MeasureText(d.Who, L.T.CaptionStrong, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            var left = Math.Min((x0 + x1) / 2 - tw / 2f, plot.Right - tw);
            if (left < free) continue;
            TextRenderer.DrawText(g, d.Who, L.T.CaptionStrong, new Point((int)left, (int)yLow + L.S(8)), p.Text2,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            free = left + tw + L.S(12);
        }
    }

    /// <summary>Wispr Flow's three numbers, for what Viblyy gives: answers, quiet, days in a row.</summary>
    private void DrawFoot(Graphics g, int top, WindowState state)
    {
        var p = L.P;
        var pad = L.S(24);
        using (var line = new Pen(p.Line)) g.DrawLine(line, 1, top, Width - 2, top);

        WindowText.Stat[] stats =
        [
            WindowText.AnswersToday(state.Today.Answers),
            WindowText.QuietToday(state.Today.Quiet),
            WindowText.Streak(state.Streak),
        ];
        var column = (Width - pad * 2) / stats.Length;
        var y = top + 1 + L.S(16);
        for (var i = 0; i < stats.Length; i++)
        {
            var x = pad + i * column;
            if (i > 0)
            {
                using var rule = new Pen(p.Line);
                g.DrawLine(rule, x, y, x, y + L.T.Subtitle.Height + L.T.Caption.Height);
                x += L.S(16);
            }
            var stat = stats[i];
            TextRenderer.DrawText(g, stat.Value, L.T.Subtitle, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
            if (stat.Unit.Length > 0)
            {
                var w = TextRenderer.MeasureText(stat.Value, L.T.Subtitle, Size.Empty, TextFormatFlags.NoPadding).Width;
                // On the number's baseline.
                var baseline = y + (int)(L.T.Subtitle.Height * 0.78f) - (int)(L.T.Body.Height * 0.78f);
                TextRenderer.DrawText(g, stat.Unit, L.T.Body, new Point(x + w + L.S(4), baseline), p.Text2, TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(g, stat.Label, L.T.Caption, new Rectangle(x, y + L.T.Subtitle.Height, pad + (i + 1) * column - x - L.S(8), L.T.Caption.Height),
                p.Text2, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}
