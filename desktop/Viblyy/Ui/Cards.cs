using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// One session on the Now page: where it runs, which folder, and what it is doing. Hovering
/// shows the button that makes it the only session that moves the music.
/// </summary>
internal sealed class SessionRow : Surface
{
    private readonly FluentButton _only;
    private bool _hover;

    public SessionRow(Look look, Action<SessionRow> follow) : base(look)
    {
        Radius = 4;
        _only = new FluentButton(look, "Follow only this") { Visible = false };
        _only.Click += (_, _) => follow(this);
        _only.MouseLeave += (_, _) => Track();
        _only.GotFocus += (_, _) => { _only.Visible = true; };
        _only.LostFocus += (_, _) => Track();
        Controls.Add(_only);
        TabStop = false;
        AccessibleRole = AccessibleRole.ListItem;
    }

    public SessionInfo? Session { get; private set; }
    public string Detail { get; private set; } = "";
    public bool Locked { get; private set; }

    public void Show(SessionInfo session, string detail, bool locked)
    {
        Session = session;
        Detail = detail;
        Locked = locked;
        _only.Text = locked ? "Follow every session" : "Follow only this";
        AccessibleName = $"{TrayText.Name(session)}, {detail}, {WindowText.Phase(session.Phase)}";
        PerformLayout();
        Invalidate();
    }

    public override Color Fill => _hover ? L.P.CardHover : L.P.Card;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = _only.Natural;
        _only.Bounds = new Rectangle(Width - L.S(16) - L.S(180) - L.S(16) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Session is not { } s) return;
        var p = L.P;
        var g = e.Graphics;
        var tile = new Rectangle(L.S(16), (Height - L.S(32)) / 2, L.S(32), L.S(32));
        Shapes.Fill(g, tile, L.S(4), p.ClaudeSoft);
        Shapes.Glyph(g, Glyph.For(s), L.T.Icons, p.Claude, tile);

        var textX = tile.Right + L.S(12);
        var name = TrayText.Name(s);
        var nameH = L.T.BodyStrong.Height;
        var top = (Height - nameH - L.T.Caption.Height) / 2;
        var textW = _only.Left - textX - L.S(12);
        TextRenderer.DrawText(g, name, L.T.BodyStrong, new Rectangle(textX, top, textW, nameH), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, Detail, L.T.Caption, new Rectangle(textX, top + nameH, textW, L.T.Caption.Height), p.Text3,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        var (dot, ink) = s.Phase switch
        {
            SessionPhase.Working => (p.Ok, p.Text2),
            SessionPhase.Waiting => (p.Warn, p.Warn),
            _ => (p.BrandInk, p.Text2),
        };
        var status = WindowText.Phase(s.Phase);
        var statusW = TextRenderer.MeasureText(status, L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
        var sx = Width - L.S(16) - statusW;
        TextRenderer.DrawText(g, status, L.T.Body, new Point(sx, (Height - L.T.Body.Height) / 2), ink, TextFormatFlags.NoPadding);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(dot))
            g.FillEllipse(brush, sx - L.S(16), Height / 2 - L.S(4), L.S(8), L.S(8));
        g.SmoothingMode = SmoothingMode.None;
    }

    protected override void OnMouseEnter(EventArgs e) { Track(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Track(); base.OnMouseLeave(e); }

    private void Track()
    {
        var inside = ClientRectangle.Contains(PointToClient(Cursor.Position)) || _only.Focused;
        if (inside == _hover) return;
        _hover = inside;
        _only.Visible = inside;
        Tint();
        Invalidate();
    }
}

/// <summary>One setting: an icon, what it is, a line under it, and the control that changes it.</summary>
internal sealed class SettingRow : Surface
{
    private readonly string _glyph;
    private readonly string _title;
    private readonly Func<(string Text, bool Ok)> _detail;

    public SettingRow(Look look, string glyph, string title, Func<(string Text, bool Ok)> detail, Control? action) : base(look)
    {
        Radius = 4;
        _glyph = glyph;
        _title = title;
        _detail = detail;
        Action = action;
        if (action is not null) Controls.Add(action);
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = title;
    }

    public Control? Action { get; }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Action is not null)
        {
            var size = Action switch
            {
                FluentButton b => b.Natural,
                ToggleSwitch t => t.Natural,
                Segmented t => t.Natural,
                Slider t => t.Natural,
                TextBlock t => new Size(t.NaturalWidth, t.HeightFor(int.MaxValue)),
                _ => Action.Size,
            };
            Action.Bounds = new Rectangle(Width - L.S(16) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        }
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        Shapes.Glyph(g, _glyph, L.T.Icons, p.Text2, new Rectangle(L.S(16), 0, L.S(32), Height));
        var x = L.S(16 + 32 + 16);
        var w = (Action?.Left ?? Width) - x - L.S(16);
        var (detail, ok) = _detail();
        AccessibleDescription = detail;
        var top = (Height - L.T.Body.Height - L.T.Caption.Height) / 2;
        TextRenderer.DrawText(g, _title, L.T.Body, new Rectangle(x, top, w, L.T.Body.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, detail, L.T.Caption, new Rectangle(x, top + L.T.Body.Height, w, L.T.Caption.Height),
            ok ? p.Ok : p.Text3, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}

/// <summary>The Windows InfoBar: an informational notice with its fix beside it.</summary>
internal sealed class InfoBar : Surface
{
    private readonly Func<IReadOnlyList<Run>> _text;

    public InfoBar(Look look, Func<IReadOnlyList<Run>> text, FluentButton action) : base(look)
    {
        Radius = 4;
        _text = text;
        Action = action;
        Controls.Add(action);
        AccessibleRole = AccessibleRole.Alert;
    }

    public FluentButton Action { get; }

    public override Color Fill => L.P.InfoBack;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = Action.Natural;
        Action.Bounds = new Rectangle(Width - L.S(16) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var runs = _text();
        AccessibleName = string.Concat(runs.Select(r => r.Text));
        Shapes.Glyph(e.Graphics, Glyph.Info, L.T.Icons, L.P.InfoInk, new Rectangle(L.S(16), 0, L.S(20), Height));
        var x = L.S(16 + 20 + 12);
        var w = Action.Left - x - L.S(16);
        var h = Rich.Measure(runs, w).Height;
        Rich.Draw(e.Graphics, runs, w, new Point(x, (Height - h) / 2));
    }
}

/// <summary>The program that plays and how loud it is now, with the program's own icon.</summary>
internal sealed class PlayerCard : Surface
{
    public PlayerCard(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.StaticText;
    }

    public PlayerInfo? Player { get; set; }
    public bool Ducked { get; set; }

    public Size Natural
    {
        get
        {
            var name = Player?.Name ?? "";
            var level = WindowText.Level(Ducked);
            var suffix = WindowText.LevelSuffix(Ducked);
            var levelW = TextRenderer.MeasureText(level, L.T.Subtitle, Size.Empty, TextFormatFlags.NoPadding).Width +
                         (suffix.Length == 0 ? 0 : L.S(4) + TextRenderer.MeasureText(suffix, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width);
            var nameW = TextRenderer.MeasureText(name, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
            return new Size(L.S(8 + 32 + 12 + 16) + Math.Max(levelW, nameW), L.S(64));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Player is not { } player) return;
        var p = L.P;
        var g = e.Graphics;
        var icon = new Rectangle(L.S(12), (Height - L.S(32)) / 2, L.S(32), L.S(32));
        if (player.Icon is { } image)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(image, icon);
        }
        else
        {
            Shapes.Fill(g, icon, L.S(4), p.CardHover);
            Shapes.Glyph(g, Glyph.Music, L.T.Icons, p.Text2, icon);
        }

        var x = icon.Right + L.S(12);
        var level = WindowText.Level(Ducked);
        var suffix = WindowText.LevelSuffix(Ducked);
        AccessibleName = suffix.Length == 0 ? $"{player.Name}, {level}" : $"{player.Name}, {level} {suffix}";
        var top = (Height - L.T.Caption.Height - L.T.Subtitle.Height) / 2;
        TextRenderer.DrawText(g, player.Name, L.T.Caption, new Point(x, top), p.Text3, TextFormatFlags.NoPadding);
        var y = top + L.T.Caption.Height;
        TextRenderer.DrawText(g, level, L.T.Subtitle, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        var lw = TextRenderer.MeasureText(level, L.T.Subtitle, Size.Empty, TextFormatFlags.NoPadding).Width;
        if (suffix.Length > 0) TextRenderer.DrawText(g, suffix, L.T.Caption,
            new Point(x + lw + L.S(4), y + L.T.Subtitle.Height - L.T.Caption.Height - L.S(3)), p.Text3, TextFormatFlags.NoPadding);
    }
}

/// <summary>What was turned down: a name to show and the program's own icon, when it has one.</summary>
internal sealed record PlayerInfo(string Name, Image? Icon);

/// <summary>
/// The welcome on first start: what Viblyy does, in one heading and one picture of the curve.
/// Closed with its cross, and then not shown again.
/// </summary>
internal sealed class IntroCard : Surface
{
    private const string Heading1 = "Read in peace.";
    private const string Heading2 = "Viblyy handles the volume.";
    private const string Body =
        "When Claude has answered, your music drops so you can read. The moment you send your next message, it comes back up. You never touch the volume.";

    public IntroCard(Look look, Action dismiss) : base(look)
    {
        Close = new FluentButton(look, "", ButtonKind.Subtle, Glyph.Close) { AccessibleName = "Close the welcome" };
        Close.Click += (_, _) => dismiss();
        Controls.Add(Close);
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = $"{Heading1} {Heading2} {Body}";
    }

    public FluentButton Close { get; }

    private int PictureWidth => L.S(340);

    public int HeightFor(int width)
    {
        var textW = width - L.S(24) - PictureWidth - L.S(32) - L.S(64);
        var body = Rich.Measure([new Run(Body, L.T.Body, L.P.Text2)], textW).Height;
        return L.S(24) + L.T.Title.Height * 2 + L.S(8) + body + L.S(24);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Close.Bounds = new Rectangle(Width - L.S(12 + 32), L.S(12), L.S(32), L.S(32));
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var x = L.S(24);
        var picture = new Rectangle(Width - L.S(64) - PictureWidth, (Height - L.S(108)) / 2, PictureWidth, L.S(108));
        var textW = picture.X - L.S(32) - x;
        var y = L.S(24);
        TextRenderer.DrawText(g, Heading1, L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Title.Height;
        TextRenderer.DrawText(g, Heading2, L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Title.Height + L.S(8);
        Rich.Draw(g, [new Run(Body, L.T.Body, p.Text2)], textW, new Point(x, y));
        DrawPicture(g, picture);
    }

    // Up, down when Claude answers, up again when you send: the whole product in one line.
    private void DrawPicture(Graphics g, Rectangle r)
    {
        var p = L.P;
        float X(float f) => r.X + f * r.Width;
        float top = r.Y + r.Height * 0.2f, low = r.Y + r.Height * 0.73f, bottom = r.Bottom - L.T.CaptionStrong.Height - L.S(4);
        var points = new[]
        {
            new PointF(X(0), top), new PointF(X(0.315f), top), new PointF(X(0.33f), low),
            new PointF(X(0.655f), low), new PointF(X(0.67f), top), new PointF(X(1), top),
        };
        using (var fill = new GraphicsPath())
        {
            fill.AddLines(points);
            fill.AddLine(X(1), top, X(1), bottom);
            fill.AddLine(X(1), bottom, X(0), bottom);
            fill.CloseFigure();
            using var brush = new SolidBrush(p.CurveFill);
            g.FillPath(brush, fill);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(p.BrandInk, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points);
        using (var dot = new SolidBrush(p.Text))
        {
            var d = L.S(8);
            g.FillEllipse(dot, X(0.3225f) - d / 2f, (top + low) / 2 - d / 2f, d, d);
            g.FillEllipse(dot, X(0.6625f) - d / 2f, (top + low) / 2 - d / 2f, d, d);
        }
        g.SmoothingMode = SmoothingMode.None;

        var caption = L.T.CaptionStrong;
        var ly = r.Bottom - caption.Height;
        var answers = "Claude answers";
        var aw = TextRenderer.MeasureText(answers, caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, answers, caption, new Point((int)X(0.31f) - aw, ly), p.Text2, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "You send", caption, new Point((int)X(0.69f), ly), p.Text2, TextFormatFlags.NoPadding);
        var read = "you read";
        var rw = TextRenderer.MeasureText(read, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, read, L.T.Caption, new Point((int)X(0.4925f) - rw / 2, (int)low - L.T.Caption.Height - L.S(2)), p.Text3, TextFormatFlags.NoPadding);
    }
}

/// <summary>
/// The level of the music over the last fifteen minutes. Each dip is an answer, named after
/// the session that gave it; the dot is now. Under it, what today added up to.
/// </summary>
internal sealed class CurveView : Surface
{
    public CurveView(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.Chart;
        AccessibleName = "The music's level over the last 15 minutes";
    }

    public IReadOnlyList<Dip> Dips { get; set; } = [];
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;
    public bool Ducked { get; set; }
    public IReadOnlyList<(string Text, bool Bold)> Today { get; set; } = [];

    public int Natural => L.S(16 + 150 + 8) + L.T.Caption.Height + L.S(12);

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var axisW = L.S(40);
        var plot = new Rectangle(L.S(16) + axisW, L.S(16), Width - L.S(32) - axisW, L.S(150));
        float yFull = plot.Y + L.S(20), yLow = plot.Y + L.S(118), yBottom = plot.Bottom;

        using (var grid = new Pen(p.Grid) { DashPattern = [2f, 4f] })
        {
            g.DrawLine(grid, plot.X, yFull, Width - L.S(16), yFull);
            g.DrawLine(grid, plot.X, yLow, Width - L.S(16), yLow);
        }
        TextRenderer.DrawText(g, "100 %", L.T.Caption, new Point(L.S(16), (int)yFull - L.T.Caption.Height / 2), p.Text3, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, WindowText.Level(true), L.T.Caption, new Point(L.S(16), (int)yLow - L.T.Caption.Height / 2), p.Text3, TextFormatFlags.NoPadding);

        var from = Now - LevelHistory.Window;
        var span = (float)LevelHistory.Window.TotalSeconds;
        var ramp = L.S(6);
        float X(DateTimeOffset t) => plot.X + (float)Math.Clamp((t - from).TotalSeconds / span, 0, 1) * (plot.Width - L.S(8));

        var points = new List<PointF> { new(plot.X, yFull) };
        foreach (var d in Dips)
        {
            var x0 = X(d.Start);
            var x1 = d.End is { } end ? X(end) : X(Now);
            // A dip narrower than its two ramps would draw a line that crosses itself.
            var r = Math.Min(ramp, Math.Max(0, (x1 - x0) / 2));
            if (d.Start > from) { points.Add(new PointF(x0, yFull)); points.Add(new PointF(x0 + r, yLow)); }
            else { points[^1] = new PointF(plot.X, yLow); }
            if (d.End is not null) { points.Add(new PointF(x1 - r, yLow)); points.Add(new PointF(x1, yFull)); }
            else points.Add(new PointF(x1, yLow));
        }
        var nowX = X(Now);
        if (points[^1].X < nowX) points.Add(new PointF(nowX, points[^1].Y));

        using (var fill = new GraphicsPath())
        {
            fill.AddLines(points.ToArray());
            fill.AddLine(points[^1].X, points[^1].Y, points[^1].X, yBottom);
            fill.AddLine(points[^1].X, yBottom, plot.X, yBottom);
            fill.CloseFigure();
            using var brush = new SolidBrush(p.CurveFill);
            g.FillPath(brush, fill);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Dips.Count == 0 ? p.Ok : p.BrandInk, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points.ToArray());
        using (var dot = new SolidBrush(p.Text))
        {
            var d = L.S(8);
            g.FillEllipse(dot, nowX - d / 2f, points[^1].Y - d / 2f, d, d);
        }
        g.SmoothingMode = SmoothingMode.None;

        // Each dip is named after who answered, centred under it. A name may be wider than its
        // dip; it is left out only where it would run into the name before it or off the plot.
        var free = (float)plot.X;
        foreach (var d in Dips)
        {
            var x0 = Math.Max(X(d.Start), plot.X);
            var x1 = d.End is { } end ? X(end) : X(Now);
            var tw = TextRenderer.MeasureText(d.Who, L.T.CaptionStrong, Size.Empty, TextFormatFlags.NoPadding).Width;
            var left = Math.Min((x0 + x1) / 2 - tw / 2f, Width - L.S(16) - tw);
            if (left < free) continue;
            TextRenderer.DrawText(g, d.Who, L.T.CaptionStrong,
                new Point((int)left, (int)yLow + L.S(8)), p.Text2, TextFormatFlags.NoPadding);
            free = left + tw + L.S(12);
        }

        var axisY = plot.Bottom + L.S(8);
        TextRenderer.DrawText(g, "15 min ago", L.T.Caption, new Point(plot.X, axisY), p.Text3, TextFormatFlags.NoPadding);
        var nowW = TextRenderer.MeasureText("now", L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, "now", L.T.Caption, new Point(Width - L.S(16) - nowW, axisY), p.Text3, TextFormatFlags.NoPadding);

        var runs = Today.Select(t => new Run(t.Text, t.Bold ? L.T.CaptionStrong : L.T.Caption, t.Bold ? p.Text : p.Text2)).ToList();
        AccessibleDescription = string.Concat(Today.Select(t => t.Text));
        var todayW = Rich.Measure(runs, int.MaxValue).Width;
        Rich.Draw(g, runs, int.MaxValue, new Point(plot.X + (plot.Width - todayW) / 2, axisY));
    }
}
