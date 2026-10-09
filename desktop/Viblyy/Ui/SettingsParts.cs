using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// One page of Settings, named in the column on the left: an icon, the page's name, and a
/// line under it that says how the page stands, so most questions are answered without
/// opening it. Windows' own Settings marks the page that is open with a short pill at the
/// row's left edge; so does this.
/// </summary>
internal sealed class RailItem : Painted
{
    private readonly string _glyph;
    private readonly string _title;
    private readonly Func<(string Text, bool Ok)> _summary;
    private bool _hover, _selected;

    public RailItem(Look look, string glyph, string title, Func<(string Text, bool Ok)> summary) : base(look)
    {
        _glyph = glyph;
        _title = title;
        _summary = summary;
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PageTab;
        AccessibleName = title;
    }

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        if (_selected || _hover) Shapes.Fill(g, ClientRectangle, L.S(4), _selected ? p.Card : p.CardHover);
        if (_selected)
        {
            var pill = new Rectangle(0, Height / 2 - L.S(8), L.S(3), L.S(16));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Shapes.Rounded(pill, L.S(1)))
            using (var brush = new SolidBrush(p.BrandInk))
                g.FillPath(brush, path);
            g.SmoothingMode = SmoothingMode.None;
        }

        Shapes.Glyph(g, _glyph, L.T.Icons, _selected ? p.Text : p.Text2, new Rectangle(L.S(8), 0, L.S(32), Height));
        var x = L.S(8 + 32 + 8);
        var w = Math.Max(0, Width - x - L.S(8));
        var (summary, ok) = _summary();
        AccessibleDescription = summary;
        var top = (Height - L.T.BodyStrong.Height - L.T.Caption.Height) / 2;
        const TextFormatFlags oneLine = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, _title, L.T.BodyStrong, new Rectangle(x, top, w, L.T.BodyStrong.Height), p.Text, oneLine);
        TextRenderer.DrawText(g, summary, L.T.Caption, new Rectangle(x, top + L.T.BodyStrong.Height, w, L.T.Caption.Height), ok ? p.Ok : p.Text3, oneLine);

        if (Focused && ShowFocusCues)
            using (var pen = new Pen(p.Text, L.S(2)))
                g.DrawRectangle(pen, Rectangle.Inflate(ClientRectangle, -L.S(2), -L.S(2)));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }
}

/// <summary>
/// One setting as a tile: an icon, what it is, a sentence under it that may wrap, and the
/// control that changes it at the tile's foot. The tiles of a page share its width and its
/// height, the way the setup's tiles do, so a page of three settings and a page of six both
/// end where the window does.
///
/// A connection's tile carries Claude's colours on its icon and its state in the corner, in
/// a word and a dot, like a session's row. A switch sits in that corner instead: it is its
/// own state.
/// </summary>
internal sealed class SettingTile : Surface
{
    private readonly string? _glyph;
    private readonly string _title;
    private readonly Func<(string Text, bool Ok)> _hint;
    private readonly Func<(string Text, bool Ok)?>? _state;
    private readonly bool _claude;

    public SettingTile(Look look, string? glyph, string title, Func<(string Text, bool Ok)> hint, Control? action,
        Func<(string Text, bool Ok)?>? state = null, bool claude = false) : base(look)
    {
        _glyph = glyph;
        _title = title;
        _hint = hint;
        _state = state;
        _claude = claude;
        Action = action;
        if (action is not null) Controls.Add(action);
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = title;
    }

    public Control? Action { get; }

    private bool ActionOnTop => Action is ToggleSwitch;

    private int TitleTop => L.S(16) + (_glyph is null ? 0 : L.S(32 + 8));

    private IReadOnlyList<Run> HintRuns()
    {
        var (text, ok) = _hint();
        return [new Run(text, L.T.Caption, ok ? L.P.Ok : L.P.Text3)];
    }

    /// <summary>The least height at this width: everything it shows, with the sentence wrapped.</summary>
    public int Least(int width)
    {
        var text = Rich.Measure(HintRuns(), Math.Max(L.S(80), width - L.S(32))).Height;
        var foot = Action is null || ActionOnTop ? L.S(16) : L.S(12 + 32 + 16);
        return TitleTop + L.T.BodyStrong.Height + L.S(4) + text + foot;
    }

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
                Slider => new Size(Math.Max(L.S(120), Width - L.S(32)), L.S(32)),
                TextBlock t => new Size(Math.Min(t.NaturalWidth, Math.Max(0, Width - L.S(32))), t.HeightFor(int.MaxValue)),
                _ => Action.Size,
            };
            Action.Bounds = ActionOnTop
                ? new Rectangle(Width - L.S(16) - size.Width, L.S(16), size.Width, size.Height)
                : new Rectangle(L.S(16), Height - L.S(16) - size.Height, size.Width, size.Height);
        }
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var x = L.S(16);

        if (_glyph is not null)
        {
            var box = new Rectangle(x, L.S(16), L.S(32), L.S(32));
            if (_claude)
            {
                Shapes.Fill(g, box, L.S(4), p.ClaudeSoft);
                Shapes.Glyph(g, _glyph, L.T.Icons, p.Claude, box);
            }
            // A bare glyph is drawn from the tile's own left edge, not from the middle of a box.
            else Shapes.Glyph(g, _glyph, L.T.Icons, p.Text2, new Rectangle(x - L.S(6), L.S(16), L.S(32), L.S(32)));
        }

        if (_state?.Invoke() is { } state)
        {
            var sw = TextRenderer.MeasureText(state.Text, L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
            var sx = Width - x - sw;
            var mid = L.S(16) + L.S(16);
            TextRenderer.DrawText(g, state.Text, L.T.Body, new Point(sx, mid - L.T.Body.Height / 2), state.Ok ? p.Ok : p.Text2, TextFormatFlags.NoPadding);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(state.Ok ? p.Ok : p.Text3))
                g.FillEllipse(dot, sx - L.S(16), mid - L.S(4), L.S(8), L.S(8));
            g.SmoothingMode = SmoothingMode.None;
        }

        var top = TitleTop;
        TextRenderer.DrawText(g, _title, L.T.BodyStrong, new Rectangle(x, top, Math.Max(0, Width - x * 2), L.T.BodyStrong.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        var runs = HintRuns();
        AccessibleDescription = runs[0].Text;
        Rich.Draw(g, runs, Math.Max(L.S(80), Width - x * 2), new Point(x, top + L.T.BodyStrong.Height + L.S(4)));
    }
}

/// <summary>
/// The picture over the Music settings: one answer, from the send to the next send, and the
/// music's level through it. It says with a line what the three choices under it say in
/// words: where in the answer the music goes down ("When it's done", "As it arrives"), how
/// far ("Turn down to"), or all the way ("Pause"). Changing a choice moves the line.
/// </summary>
internal sealed class HowView : Surface
{
    private const float AtDone = 0.56f, AtArrives = 0.22f, Back = 0.82f, Ramp = 0.035f;

    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 16 };
    private MusicMode _mode;
    private float _at = AtDone, _atTo = AtDone;
    private float _level = Prefs.DefaultDuckLevel / 100f, _levelTo = Prefs.DefaultDuckLevel / 100f;
    private bool _shown;

    public HowView(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.Diagram;
        AccessibleName = "Where in an answer the music goes down, and how far";
        _clock.Tick += (_, _) => Step();
    }

    public void Show(MusicMode mode, DuckAt at, int percent)
    {
        _mode = mode;
        _atTo = at == DuckAt.AsItArrives ? AtArrives : AtDone;
        _levelTo = mode == MusicMode.Pause ? 0f : Math.Clamp(percent, 0, 100) / 100f;
        if (!_shown || !SystemInformation.UIEffectsEnabled || !Visible)
        {
            _shown = true;
            _at = _atTo;
            _level = _levelTo;
            _clock.Stop();
        }
        else if (Math.Abs(_at - _atTo) > 0.001f || Math.Abs(_level - _levelTo) > 0.001f) _clock.Start();
        Invalidate();
    }

    private void Step()
    {
        _at += (_atTo - _at) * 0.2f;
        _level += (_levelTo - _level) * 0.2f;
        if (Math.Abs(_at - _atTo) < 0.002f && Math.Abs(_level - _levelTo) < 0.002f)
        {
            _at = _atTo;
            _level = _levelTo;
            _clock.Stop();
        }
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _clock.Stop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _clock.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>The music's level at a point of the answer, 0 at its start and 1 at the next one's.</summary>
    private float LevelAt(float k)
    {
        static float Ease(float t) => 1 - MathF.Pow(1 - Math.Clamp(t, 0f, 1f), 3);
        if (k < _at) return 1;
        if (k < _at + Ramp) return 1 - (1 - _level) * Ease((k - _at) / Ramp);
        if (k < Back) return _level;
        if (k < Back + Ramp) return _level + (1 - _level) * Ease((k - Back) / Ramp);
        return 1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        int left = L.S(16), right = Width - L.S(16);
        float top = L.S(16), floor = Height - L.S(48);
        if (right - left < L.S(120) || floor - top < L.S(24)) return;

        float X(float k) => left + k * (right - left);
        float Y(float level) => top + (1 - level) * (floor - top);

        var points = new List<PointF>();
        for (var x = left; x <= right; x += 2) points.Add(new PointF(x, Y(LevelAt((x - left) / (float)(right - left)))));

        var ink = p.BrandInk;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var fill = new GraphicsPath())
        {
            fill.AddLines(points.ToArray());
            fill.AddLine(points[^1].X, points[^1].Y, points[^1].X, floor + L.S(8));
            fill.AddLine(points[^1].X, floor + L.S(8), left, floor + L.S(8));
            fill.CloseFigure();
            using var brush = new LinearGradientBrush(new RectangleF(left, top - 2, right - left, floor + L.S(8) - top + 4),
                Color.FromArgb(p.IsDark ? 64 : 40, ink), Color.FromArgb(0, ink), LinearGradientMode.Vertical);
            g.FillPath(brush, fill);
        }
        using (var pen = new Pen(ink, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points.ToArray());

        // Under the line: Claude writing, then the reading, between two sends.
        float barY = Height - L.S(32), barH = L.S(4);
        using (var writes = new SolidBrush(p.Claude))
            g.FillRectangle(writes, X(0.18f), barY, X(AtDone) - X(0.18f), barH);
        using (var reads = new SolidBrush(Color.FromArgb(140, ink)))
            g.FillRectangle(reads, X(AtDone), barY, X(Back) - X(AtDone), barH);
        using (var send = new SolidBrush(p.Text))
        {
            var d = L.S(7);
            foreach (var k in new[] { 0.08f, Back })
                g.FillEllipse(send, X(k) - d / 2f, barY + barH / 2 - d / 2f, d, d);
        }
        g.SmoothingMode = SmoothingMode.None;

        var labelY = Height - L.S(8) - L.T.Caption.Height;
        void Mark(string text, float at, bool centred)
        {
            var w = TextRenderer.MeasureText(text, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
            var x = centred ? at - w / 2f : at;
            TextRenderer.DrawText(g, text, L.T.Caption, new Point((int)Math.Clamp(x, left, Math.Max(left, right - w)), labelY), p.Text3, TextFormatFlags.NoPadding);
        }
        Mark(WindowText.HowSend, X(0.08f) - L.S(4), false);
        Mark(WindowText.HowWrites, X((0.18f + AtDone) / 2), true);
        Mark(WindowText.HowRead, X((AtDone + Back) / 2), true);
        Mark(WindowText.HowSend, X(Back) - L.S(4), false);

        // How far down, written over the low stretch.
        var level = _mode == MusicMode.Pause ? WindowText.Level(true, MusicMode.Pause, 0) : WindowText.Percent((int)Math.Round(_level * 100));
        var lw = TextRenderer.MeasureText(level, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        var lx = X((_at + Ramp + Back) / 2) - lw / 2f;
        var ly = Math.Max(top, Y(_level) - L.S(6) - L.T.Caption.Height);
        TextRenderer.DrawText(g, level, L.T.Caption, new Point((int)lx, (int)ly), p.Text2, TextFormatFlags.NoPadding);
        AccessibleDescription = level;
    }
}
