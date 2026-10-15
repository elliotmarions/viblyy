using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// The panel above the clock that a left click on the icon opens: the state of the music,
/// the hand that brings it back, the sessions, and a pause — the few things someone wants
/// in two seconds without a window (EarTrumpet and Windows' own volume flyout work the same
/// way). It closes when it loses focus, like every flyout in Windows.
/// </summary>
internal sealed class Flyout : Form
{
    private readonly Look _look;
    private readonly Func<WindowState> _state;
    private readonly WindowActions _do;
    private readonly FlyoutView _view;
    private readonly FluentButton _settings, _back, _pause, _open;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private DateTimeOffset _hiddenAt;

    public Flyout(Look look, Func<WindowState> state, WindowActions actions)
    {
        _look = look;
        _state = state;
        _do = actions;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        DoubleBuffered = true;
        Text = "Viblyy";

        _view = new FlyoutView(look);
        _settings = new FluentButton(look, "", ButtonKind.Subtle, Glyph.Settings) { AccessibleName = "Settings" };
        _settings.Click += (_, _) => { Hide(); _do.OpenSettings(); };
        _back = new FluentButton(look, "Music back up now");
        _back.Click += (_, _) =>
        {
            if (_view.State?.View.IsPaused(DateTimeOffset.Now) == true) _do.Resume(); else _do.BringMusicBack();
        };
        _pause = new FluentButton(look, "Pause for 1 hour", ButtonKind.Subtle);
        _pause.Click += (_, _) => _do.Pause(WindowText.PauseChoice.OneHour);
        _open = new FluentButton(look, "Open Viblyy");
        _open.Click += (_, _) => { Hide(); _do.OpenWindow(); };
        _view.Controls.AddRange([_settings, _back, _pause, _open]);
        Controls.Add(_view);

        _tick.Tick += (_, _) => Refresh(_state());
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    /// <summary>Opens above the notification area, or closes if it is already open — a second click on the icon is a toggle.</summary>
    public void Toggle()
    {
        // The click that takes focus from the flyout arrives here after Deactivate has hidden
        // it; without this it would open again at once.
        if (Visible || DateTimeOffset.Now - _hiddenAt < TimeSpan.FromMilliseconds(300)) { Hide(); return; }
        Rescale();
        Refresh(_state());
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Right - Width - _look.S(12), area.Bottom - Height - _look.S(12));
        Show();
        Activate();
        _tick.Start();
    }

    public void Refresh(WindowState state)
    {
        var now = state.Now;
        var paused = state.View.IsPaused(now);
        _view.State = state;
        _back.Visible = paused || state.View.Ducked;
        _back.Text = paused ? "Resume" : "Music back up now";
        _pause.Visible = !paused;

        var S = _look.S;
        var width = S(368);
        var y = _view.Measure(width);
        _back.Bounds = new Rectangle(S(16), y, width - S(32), S(32));
        if (_back.Visible) y += S(32 + 12);
        y += _view.SessionsHeight;
        y += S(12);
        var footTop = y + S(1) + S(12);
        _pause.Bounds = new Rectangle(S(16), footTop, _pause.Natural.Width, S(32));
        var openW = _open.Natural.Width;
        _open.Bounds = new Rectangle(width - S(16) - openW, footTop, openW, S(32));
        _settings.Bounds = new Rectangle(width - S(12 + 32), S(8), S(32), S(32));
        _view.SessionsTop = _back.Visible ? _back.Bottom + S(12) : _back.Top;
        _view.FootLine = y;
        ClientSize = new Size(width, footTop + S(32) + S(16));
        _view.Bounds = ClientRectangle;
        foreach (Control c in _view.Controls) c.BackColor = _look.P.Card;
        _view.BackColor = _look.P.Card;
        BackColor = _look.P.Card;
        _view.Invalidate(true);
    }

    private void Rescale()
    {
        // Only the first opening: the handle outlives Hide, and a second CreateHandle throws
        // "Window handle already exists", which reached people as .NET's crash dialog.
        if (!IsHandleCreated) CreateHandle();
        var scale = DeviceDpi / 96f;
        if (Math.Abs(_look.T.Scale - scale) > 0.01f)
        {
            var old = _look.T;
            _look.T = new TypeRamp(scale);
            old.Dispose();
        }
        _look.P = Palette.Current;
        if (IsHandleCreated) Dwm.Apply(Handle, _look.P);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Hide();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _tick.Stop();
            _hiddenAt = DateTimeOffset.Now;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Hide(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>What the flyout draws itself: the mark, the state, the mini curve with the player, the sessions.</summary>
internal sealed class FlyoutView : Painted
{
    private const int MiniHeight = 44;

    public FlyoutView(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.Pane;
        AccessibleName = "Viblyy";
    }

    public WindowState? State { get; set; }
    public int SessionsTop { get; set; }
    public int FootLine { get; set; }
    public int SessionsHeight => Math.Min(State?.View.Sessions.Count ?? 0, 4) * L.S(32);

    private int _miniTop;

    /// <summary>Lays out the top part for this width and returns where the button goes.</summary>
    public int Measure(int width)
    {
        var y = L.S(16) + L.S(16) + L.S(12); // the mark's row
        y += L.T.Subtitle.Height + L.S(2) + L.T.Caption.Height * WhyLines(width) + L.S(12);
        _miniTop = y;
        y += L.S(8) + L.S(MiniHeight) + L.S(8) + L.S(24) + L.S(8);
        return y + L.S(8);
    }

    private int WhyLines(int width)
    {
        if (State is null) return 1;
        var why = WindowText.WhyShort(State.View, State.Now);
        var runs = Runs(why);
        return Math.Max(1, Rich.Measure(runs, width - L.S(32)).Height / L.T.Caption.Height);
    }

    private IReadOnlyList<Run> Runs(Sentence why) => why.Bold is null
        ? [new Run(why.Rest, L.T.Caption, L.P.Text2)]
        : [new Run(why.Bold, L.T.CaptionStrong, L.P.Text), new Run(why.Rest, L.T.Caption, L.P.Text2)];

    protected override void OnPaint(PaintEventArgs e)
    {
        if (State is not { } state) return;
        var p = L.P;
        var g = e.Graphics;
        var v = state.View;
        var x = L.S(16);
        var w = Width - L.S(32);

        using (var edge = new Pen(p.Line)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);

        // The mark and the name, as in the window's title bar.
        var mark = new Rectangle(x, L.S(16), L.S(16), L.S(16));
        using (var icon = TrayIcons.Draw(TrayIcons.Of(v, state.Now), mark.Width)) g.DrawIcon(icon, mark);
        TextRenderer.DrawText(g, "Viblyy", L.T.Caption, new Point(mark.Right + L.S(8), mark.Y + (mark.Height - L.T.Caption.Height) / 2), p.Text2, TextFormatFlags.NoPadding);

        var y = mark.Bottom + L.S(12);
        TextRenderer.DrawText(g, WindowText.Title(v, state.Now), L.T.Subtitle, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Subtitle.Height + L.S(2);
        var why = WindowText.WhyShort(v, state.Now);
        Rich.Draw(g, Runs(why), w, new Point(x, y));
        AccessibleName = $"{WindowText.Title(v, state.Now)}. {why.Bold}{why.Rest}";

        // The mini curve and the player, on one card.
        var card = new Rectangle(x, _miniTop, w, L.S(8 + MiniHeight + 8 + 24 + 8));
        Shapes.Fill(g, card, L.S(4), p.CardHover, p.Line);
        DrawMini(g, new Rectangle(card.X + L.S(12), card.Y + L.S(8), card.Width - L.S(24), L.S(MiniHeight)), state);
        var row = card.Y + L.S(8 + MiniHeight + 8);
        var iconBox = new Rectangle(card.X + L.S(12), row, L.S(24), L.S(24));
        // The track's cover when the player gives one, as on the Now page; else the program's own icon.
        if ((state.Player?.Cover ?? state.Player?.Icon) is { } image)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(image, iconBox);
        }
        else Shapes.Glyph(g, Glyph.Music, L.T.Icons, p.Text2, iconBox);
        var level = WindowText.Level(v.Ducked && state.Player is not { OutOfReach: true });
        var lw = TextRenderer.MeasureText(level, L.T.Subtitle, Size.Empty, TextFormatFlags.NoPadding).Width;
        var nameX = iconBox.Right + L.S(12);
        TextRenderer.DrawText(g, state.Player?.Title ?? state.Player?.Name ?? "Music", L.T.Body,
            new Rectangle(nameX, row + (L.S(24) - L.T.Body.Height) / 2, Math.Max(0, card.Right - L.S(12) - lw - L.S(12) - nameX), L.T.Body.Height), p.Text2,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, level, L.T.Subtitle, new Point(card.Right - L.S(12) - lw, row + (L.S(24) - L.T.Subtitle.Height) / 2), p.Text, TextFormatFlags.NoPadding);

        // Up to four sessions: the folder and what it is doing.
        y = SessionsTop;
        foreach (var s in v.Sessions.Take(4))
        {
            var tile = new Rectangle(x, y + L.S(4), L.S(24), L.S(24));
            Shapes.Fill(g, tile, L.S(4), p.ClaudeSoft);
            Shapes.Glyph(g, Glyph.For(s), L.T.SmallIcons, p.Claude, tile);
            TextRenderer.DrawText(g, TrayText.Name(s), L.T.Body, new Rectangle(tile.Right + L.S(12), y, w / 2, L.S(32)), p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            var (dot, ink) = s.Phase switch
            {
                SessionPhase.Working => (p.Ok, p.Text2),
                SessionPhase.Waiting => (p.Warn, p.Warn),
                _ => (p.BrandInk, p.Text2),
            };
            var status = s.Phase == SessionPhase.Waiting ? "Waiting for approval" : WindowText.Phase(s.Phase);
            var sw = TextRenderer.MeasureText(status, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
            var sx = x + w - sw;
            TextRenderer.DrawText(g, status, L.T.Caption, new Point(sx, y + (L.S(32) - L.T.Caption.Height) / 2), ink, TextFormatFlags.NoPadding);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(dot)) g.FillEllipse(brush, sx - L.S(14), y + L.S(16) - L.S(4), L.S(8), L.S(8));
            g.SmoothingMode = SmoothingMode.None;
            y += L.S(32);
        }

        using (var line = new Pen(p.Line)) g.DrawLine(line, x, FootLine, x + w, FootLine);
    }

    private void DrawMini(Graphics g, Rectangle r, WindowState state)
    {
        var p = L.P;
        var from = state.Now - LevelHistory.Window;
        var span = (float)LevelHistory.Window.TotalSeconds;
        float X(DateTimeOffset t) => r.X + (float)Math.Clamp((t - from).TotalSeconds / span, 0, 1) * (r.Width - L.S(4));
        float up = r.Y + L.S(4), down = r.Bottom - L.S(4);
        var ramp = L.S(3);
        var points = new List<PointF> { new(r.X, up) };
        foreach (var d in state.Dips)
        {
            var x0 = X(d.Start);
            var x1 = X(d.End ?? state.Now);
            // A dip narrower than its two ramps would draw a line that crosses itself.
            var rr = Math.Min(ramp, Math.Max(0, (x1 - x0) / 2));
            if (d.Start > from) { points.Add(new PointF(x0, up)); points.Add(new PointF(x0 + rr, down)); }
            else points[^1] = new PointF(r.X, down);
            if (d.End is not null) { points.Add(new PointF(x1 - rr, down)); points.Add(new PointF(x1, up)); }
        }
        var nowX = X(state.Now);
        if (points[^1].X < nowX) points.Add(new PointF(nowX, points[^1].Y));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(state.Dips.Count == 0 ? p.Ok : p.BrandInk, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points.ToArray());
        using (var dot = new SolidBrush(p.Text))
            g.FillEllipse(dot, nowX - L.S(3), points[^1].Y - L.S(3), L.S(6), L.S(6));
        g.SmoothingMode = SmoothingMode.None;
    }
}
