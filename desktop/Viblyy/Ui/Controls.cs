using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;

namespace Viblyy.Ui;

/// <summary>A piece of text in one font and colour. A sentence is a list of these.</summary>
internal readonly record struct Run(string Text, Font Font, Color Color);

/// <summary>
/// Word-wrapped text in more than one font, for the sentences that set a name or a number in
/// semibold. TextRenderer draws each word, so the text looks like every other text in Windows.
/// </summary>
internal static partial class Rich
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    public static Size Measure(IReadOnlyList<Run> runs, int width) => Lay(runs, width, null, Point.Empty, out _);

    /// <summary>Also where the last word ends, from the text's own corner: where a caret after it stands.</summary>
    public static Size Measure(IReadOnlyList<Run> runs, int width, out Point end) => Lay(runs, width, null, Point.Empty, out end);

    public static void Draw(Graphics g, IReadOnlyList<Run> runs, int width, Point at) => Lay(runs, width, g, at, out _);

    private static Size Lay(IReadOnlyList<Run> runs, int width, Graphics? g, Point at, out Point end)
    {
        int x = 0, y = 0, line = 0, widest = 0, space = 0;
        foreach (var run in runs)
        {
            line = Math.Max(line, run.Font.Height);
            foreach (var word in Words().Split(run.Text).Where(w => w.Length > 0))
            {
                var size = TextRenderer.MeasureText(word, run.Font, Size.Empty, Flags);
                if (x > 0 && x + size.Width - TrailingSpace(word, run.Font) > width)
                {
                    widest = Math.Max(widest, x);
                    x = 0;
                    y += line;
                    if (word.Trim().Length == 0) continue;
                }
                g?.Let(gr => TextRenderer.DrawText(gr, word, run.Font, new Point(at.X + x, at.Y + y), run.Color, Flags));
                x += size.Width;
                space = TrailingSpace(word, run.Font);
            }
        }
        widest = Math.Max(widest, x);
        end = new Point(x - space, y);
        return new Size(widest, y + line);
    }

    private static int TrailingSpace(string word, Font font) =>
        word.EndsWith(' ') ? TextRenderer.MeasureText(" ", font, Size.Empty, Flags).Width : 0;

    private static void Let(this Graphics g, Action<Graphics> draw) => draw(g);

    [GeneratedRegex(@"(?<=\s)")]
    private static partial Regex Words();
}

internal static class Shapes
{
    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, Rectangle r, int radius, Color fill, Color? border = null)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), radius);
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (border is { } b) using (var pen = new Pen(b)) g.DrawPath(pen, path);
        g.SmoothingMode = SmoothingMode.None;
    }

    /// <summary>
    /// One of the window's glyphs in the middle of a box, its square of 16 drawn with a side of
    /// <paramref name="size"/>: the line, and after a bar in the data what is filled.
    /// </summary>
    public static void Glyph(Graphics g, string glyph, int size, Color color, Rectangle box)
    {
        var parts = glyph.Split('|');
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // The paths are written from the square's corner, not from the middle of its first pixel.
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TranslateTransform(box.X + (box.Width - size) / 2, box.Y + (box.Height - size) / 2);
        g.ScaleTransform(size / 16f, size / 16f);
        using (var line = PathData.Parse(parts[0]))
        using (var pen = new Pen(color, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawPath(pen, line);
        if (parts.Length > 1)
        {
            using var fill = PathData.Parse(parts[1]);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, fill);
        }
        g.Restore(state);
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}

/// <summary>
/// Reads a glyph's path. SVG's path data, as much of it as the glyphs are written in: M L H V
/// C A Z in either case, arcs of circles only, and every segment naming its command. GDI+
/// reads none of it. tools/verify-glyphs.mjs holds every glyph to these limits and does the
/// same sum for an arc, on a machine that cannot build this.
/// </summary>
internal static partial class PathData
{
    public static GraphicsPath Parse(string data)
    {
        var path = new GraphicsPath();
        var tokens = Token().Matches(data);
        var i = 0;
        float x = 0, y = 0, startX = 0, startY = 0;
        float Num() => float.Parse(tokens[i++].Value, System.Globalization.CultureInfo.InvariantCulture);
        while (i < tokens.Count)
        {
            var cmd = tokens[i++].Value[0];
            var rel = char.IsLower(cmd);
            float ox = rel ? x : 0, oy = rel ? y : 0;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    path.StartFigure();
                    x = startX = ox + Num();
                    y = startY = oy + Num();
                    break;
                case 'L':
                {
                    float ex = ox + Num(), ey = oy + Num();
                    path.AddLine(x, y, ex, ey);
                    (x, y) = (ex, ey);
                    break;
                }
                case 'H':
                {
                    var ex = ox + Num();
                    path.AddLine(x, y, ex, y);
                    x = ex;
                    break;
                }
                case 'V':
                {
                    var ey = oy + Num();
                    path.AddLine(x, y, x, ey);
                    y = ey;
                    break;
                }
                case 'C':
                {
                    float x1 = ox + Num(), y1 = oy + Num(), x2 = ox + Num(), y2 = oy + Num(), ex = ox + Num(), ey = oy + Num();
                    path.AddBezier(x, y, x1, y1, x2, y2, ex, ey);
                    (x, y) = (ex, ey);
                    break;
                }
                case 'A':
                {
                    var r = Num();
                    // The second radius and the turn of the ellipse are read past: the arcs are of circles.
                    i += 2;
                    bool large = Num() != 0, sweep = Num() != 0;
                    float ex = ox + Num(), ey = oy + Num();
                    Arc(path, x, y, r, large, sweep, ex, ey);
                    (x, y) = (ex, ey);
                    break;
                }
                case 'Z':
                    path.CloseFigure();
                    (x, y) = (startX, startY);
                    break;
                default:
                    throw new FormatException($"'{cmd}' in a glyph's path: {data}");
            }
        }
        return path;
    }

    // The centre of a circle's arc and how far round it goes, from its two ends and SVG's two
    // flags. GDI+ wants the circle's box and two angles, clockwise in degrees, as SVG turns.
    private static void Arc(GraphicsPath path, float x0, float y0, float r, bool large, bool sweep, float x1, float y1)
    {
        double dx = x1 - x0, dy = y1 - y0, chord = Math.Sqrt(dx * dx + dy * dy);
        if (chord == 0) return;
        var radius = Math.Max(r, chord / 2);
        var off = Math.Sqrt(Math.Max(0, radius * radius - chord * chord / 4)) * (large != sweep ? 1 : -1);
        double cx = (x0 + x1) / 2 - dy / chord * off, cy = (y0 + y1) / 2 + dx / chord * off;
        var start = Math.Atan2(y0 - cy, x0 - cx);
        var turn = Math.Atan2(y1 - cy, x1 - cx) - start;
        if (sweep && turn < 0) turn += 2 * Math.PI;
        if (!sweep && turn > 0) turn -= 2 * Math.PI;
        path.AddArc((float)(cx - radius), (float)(cy - radius), (float)(radius * 2), (float)(radius * 2),
            (float)(start * 180 / Math.PI), (float)(turn * 180 / Math.PI));
    }

    [GeneratedRegex(@"[A-Za-z]|[-+]?(?:\d+\.?\d*|\.\d+)")]
    private static partial Regex Token();
}

/// <summary>A control that draws itself. Its background is whatever it sits on, set by the layout.</summary>
internal class Painted : Control
{
    protected Painted(Look look)
    {
        L = look;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
    }

    protected Look L { get; }

    protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(BackColor);
}

/// <summary>Text that wraps, in one or more runs. The runs are asked for at paint time, so a theme change needs only a repaint.</summary>
internal sealed class TextBlock : Painted
{
    private readonly Func<IReadOnlyList<Run>> _runs;

    public TextBlock(Look look, Func<IReadOnlyList<Run>> runs) : base(look)
    {
        _runs = runs;
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }

    public int HeightFor(int width) => Rich.Measure(_runs(), width).Height;

    public int NaturalWidth => Rich.Measure(_runs(), int.MaxValue).Width;

    protected override void OnPaint(PaintEventArgs e)
    {
        var runs = _runs();
        AccessibleName = string.Concat(runs.Select(r => r.Text));
        Rich.Draw(e.Graphics, runs, Width, Point.Empty);
    }
}

internal enum ButtonKind { Standard, Primary, Subtle, Cover }

/// <summary>
/// A Fluent button: 4 px corners, 32 px tall, a focus ring for the keyboard. The cover's
/// kind is the one button of the sign-in and of the welcome: taller, in the text's own
/// colour with the page's for its ink, as the site's button is when pointed at, and an
/// arrow that leans the way it leads.
/// </summary>
internal sealed class FluentButton : Painted
{
    private bool _hover, _pressed;

    public FluentButton(Look look, string text, ButtonKind kind = ButtonKind.Standard, string? glyph = null) : base(look)
    {
        Text = text;
        Kind = kind;
        Glyph = glyph;
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = text;
    }

    public ButtonKind Kind { get; set; }
    public string? Glyph { get; }

    private const string Arrow = "M3.5 8h9 M8.75 4.25l3.75 3.75l-3.75 3.75";

    public Size Natural => Kind == ButtonKind.Cover
        ? new Size(L.S(20) + TextRenderer.MeasureText(Text, LabelFont(), Size.Empty, TextFormatFlags.NoPadding).Width + L.S(12 + 20 + 18), L.S(44))
        : Glyph is not null && Text.Length == 0
        ? new Size(L.S(32), L.S(32))
        : new Size(TextRenderer.MeasureText(Text, LabelFont(), Size.Empty, TextFormatFlags.NoPadding).Width + L.S(24), L.S(32));

    private Font LabelFont() => Kind == ButtonKind.Cover ? L.T.BodyLarge : Kind == ButtonKind.Primary ? L.T.BodyStrong : L.T.Body;

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var r = ClientRectangle;
        if (Kind == ButtonKind.Cover)
        {
            var face = !Enabled ? Shapes.Mix(p.Text, p.Page, 0.55f) : _pressed ? Shapes.Mix(p.Text, p.Page, 0.25f) : _hover ? Shapes.Mix(p.Text, p.Page, 0.10f) : p.Text;
            Shapes.Fill(g, r, L.S(12), face);
            TextRenderer.DrawText(g, Text, LabelFont(), new Rectangle(L.S(20), 0, Math.Max(0, Width - L.S(20)), Height), p.Page,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            // The arrow leans the way it leads while the button is pointed at.
            Shapes.Glyph(g, Arrow, L.S(20), p.Page, new Rectangle(Width - L.S(18 + 20) + (_hover && Enabled ? L.S(3) : 0), 0, L.S(20), Height));
            if (Focused && ShowFocusCues)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var inner = Shapes.Rounded(new Rectangle(L.S(3), L.S(3), Width - L.S(6) - 1, Height - L.S(6) - 1), L.S(9));
                using var ring = new Pen(p.Page, L.S(2));
                g.DrawPath(ring, inner);
            }
            return;
        }
        var (fill, border, ink) = Kind switch
        {
            ButtonKind.Primary => (p.Brand, (Color?)p.BrandEdge, p.OnBrand),
            ButtonKind.Subtle => (BackColor, (Color?)null, p.Text),
            _ => (p.CardHover, (Color?)p.Line2, p.Text),
        };
        // Disabled: the standard button's shape with its ink faded, as Windows draws it.
        if (!Enabled) (fill, border, ink) = (Kind == ButtonKind.Subtle ? BackColor : p.CardHover, Kind == ButtonKind.Subtle ? null : p.Line, p.Text3);
        else if (_pressed) fill = Shapes.Mix(fill, p.Page, 0.35f);
        else if (_hover) fill = Kind == ButtonKind.Primary ? Shapes.Mix(fill, Color.White, 0.08f) : Shapes.Mix(fill, p.Line2, 0.45f);

        if (Kind != ButtonKind.Subtle || _hover || _pressed) Shapes.Fill(g, r, L.S(4), fill, border);

        if (Glyph is not null && Text.Length == 0)
            Shapes.Glyph(g, Glyph, L.T.SmallIcons, Kind == ButtonKind.Subtle ? p.Text3 : ink, r);
        else
            TextRenderer.DrawText(g, Text, LabelFont(), r, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        if (Focused && ShowFocusCues)
        {
            var ring = Rectangle.Inflate(r, -1, -1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Shapes.Rounded(new Rectangle(ring.X, ring.Y, ring.Width - 1, ring.Height - 1), L.S(4));
            using var pen = new Pen(p.Text, L.S(2));
            g.DrawPath(pen, path);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = _pressed = false; Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }
}

/// <summary>The Windows toggle switch, with its state written beside it: "On" or "Off".</summary>
internal sealed class ToggleSwitch : Painted
{
    private bool _checked;

    public ToggleSwitch(Look look, string name) : base(look)
    {
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
        AccessibleName = name;
    }

    public event EventHandler? Toggled;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            AccessibleDescription = value ? "On" : "Off";
            Invalidate();
        }
    }

    public Size Natural => new(L.S(40 + 12) + TextRenderer.MeasureText("Off", L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width, L.S(32));

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var track = new Rectangle(Width - L.S(40), (Height - L.S(20)) / 2, L.S(40), L.S(20));
        var label = new Rectangle(0, 0, track.X - L.S(12), Height);
        TextRenderer.DrawText(g, Checked ? "On" : "Off", L.T.Body, label, p.Text2,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Shapes.Rounded(track, track.Height / 2))
        {
            if (Checked)
            {
                using var fill = new SolidBrush(p.Brand);
                using var edge = new Pen(p.BrandEdge);
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }
            else
            {
                using var edge = new Pen(p.Text2);
                g.DrawPath(edge, path);
            }
        }
        var knob = L.S(12);
        var kx = Checked ? track.Right - L.S(4) - knob : track.X + L.S(4);
        using (var brush = new SolidBrush(Checked ? p.OnBrand : p.Text2))
            g.FillEllipse(brush, kx, track.Y + (track.Height - knob) / 2, knob, knob);
        g.SmoothingMode = SmoothingMode.None;

        if (Focused && ShowFocusCues)
            using (var pen = new Pen(p.Text, L.S(2)))
                g.DrawRectangle(pen, Rectangle.Inflate(track, L.S(3), L.S(3)));
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        Toggled?.Invoke(this, EventArgs.Empty);
        base.OnClick(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>
/// Windows' slider, with its value written beside it the way the switch writes On and Off.
/// <see cref="Moved"/> comes while the hand is on it — a drag, or a key held down — and
/// <see cref="Released"/> when it lets go; a caller that previews on the one and saves on the
/// other gets the extension's popup slider. The arrow keys move it by one, Page Up and Down
/// by ten, Home and End to the ends.
/// </summary>
internal sealed class Slider : Painted
{
    private readonly int _min, _max;
    private readonly Func<int, string> _text;
    private int _value;
    private bool _dragging, _hover;

    public Slider(Look look, string name, int min, int max, Func<int, string> text) : base(look)
    {
        _min = min;
        _max = max;
        _text = text;
        _value = min;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Slider;
        AccessibleName = name;
    }

    public event EventHandler? Moved;
    public event EventHandler? Released;

    /// <summary>Set from code without raising either event.</summary>
    public int Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, _min, _max);
            if (_value == value) return;
            _value = value;
            AccessibleDescription = _text(value);
            Invalidate();
        }
    }

    public bool Dragging => _dragging;

    private int LabelWidth => TextRenderer.MeasureText(_text(_max), L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;

    public Size Natural => new(L.S(200 + 12) + LabelWidth, L.S(32));

    private Rectangle Track => new(LabelWidth + L.S(12 + 10), Height / 2 - L.S(2), Width - LabelWidth - L.S(12 + 20), L.S(4));

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        TextRenderer.DrawText(g, _text(_value), L.T.Body, new Rectangle(0, 0, LabelWidth, Height), p.Text2,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        var track = Track;
        var x = track.X + (int)Math.Round((double)(_value - _min) / (_max - _min) * track.Width);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Shapes.Fill(g, track, track.Height / 2, p.Line2, p.Line2);
        Shapes.Fill(g, new Rectangle(track.X, track.Y, Math.Max(track.Height, x - track.X), track.Height), track.Height / 2, p.BrandInk, p.BrandInk);

        var knob = L.S(20);
        var outer = new Rectangle(x - knob / 2, Height / 2 - knob / 2, knob, knob);
        using (var fill = new SolidBrush(p.Card)) g.FillEllipse(fill, outer);
        using (var edge = new Pen(p.Line2)) g.DrawEllipse(edge, outer);
        var dot = L.S(_dragging ? 10 : _hover ? 14 : 12);
        using (var ink = new SolidBrush(p.BrandInk))
            g.FillEllipse(ink, x - dot / 2f, Height / 2f - dot / 2f, dot, dot);
        g.SmoothingMode = SmoothingMode.None;

        if (Focused && ShowFocusCues)
            using (var pen = new Pen(p.Text, L.S(2)))
                g.DrawRectangle(pen, Rectangle.Inflate(new Rectangle(track.X - L.S(10), outer.Y, track.Width + L.S(20), knob), L.S(2), L.S(2)));
    }

    private void MoveTo(int value)
    {
        value = Math.Clamp(value, _min, _max);
        if (value == _value) return;
        Value = value;
        Moved?.Invoke(this, EventArgs.Empty);
    }

    private int ValueAt(int x)
    {
        var track = Track;
        var t = track.Width <= 0 ? 0 : (double)(x - track.X) / track.Width;
        return _min + (int)Math.Round(Math.Clamp(t, 0, 1) * (_max - _min));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            _dragging = true;
            Capture = true;
            MoveTo(ValueAt(e.X));
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) MoveTo(ValueAt(e.X));
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
            Released?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End
        || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: MoveTo(_value - 1); break;
            case Keys.Right or Keys.Up: MoveTo(_value + 1); break;
            case Keys.PageDown: MoveTo(_value - 10); break;
            case Keys.PageUp: MoveTo(_value + 10); break;
            case Keys.Home: MoveTo(_min); break;
            case Keys.End: MoveTo(_max); break;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (IsInputKey(e.KeyCode)) Released?.Invoke(this, EventArgs.Empty);
        base.OnKeyUp(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>
/// Two or three choices side by side, one of them on: Windows' segmented control. A radio
/// group to a screen reader, and the arrow keys move the choice, as they do in one.
/// </summary>
internal sealed class Segmented : Painted
{
    private readonly string[] _items;
    private readonly List<Rectangle> _boxes = [];
    private int _selected;

    public Segmented(Look look, string name, params string[] items) : base(look)
    {
        _items = items;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.RadioButton;
        AccessibleName = name;
        AccessibleDescription = items[0];
    }

    /// <summary>Raised by a click or a key, never by setting <see cref="Selected"/> from code.</summary>
    public event EventHandler? Chosen;

    public int Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            AccessibleDescription = _items[value];
            Invalidate();
        }
    }

    private int ItemWidth(int i) => TextRenderer.MeasureText(_items[i], L.T.BodyStrong, Size.Empty, TextFormatFlags.NoPadding).Width + L.S(24);

    public Size Natural => new(Enumerable.Range(0, _items.Length).Sum(ItemWidth) + L.S(4) * 2, L.S(32));

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        Shapes.Fill(g, ClientRectangle, L.S(4), p.CardHover, p.Line2);
        _boxes.Clear();
        var x = L.S(4);
        for (var i = 0; i < _items.Length; i++)
        {
            var box = new Rectangle(x, L.S(4), ItemWidth(i), Height - L.S(8));
            _boxes.Add(box);
            var on = i == _selected;
            if (on) Shapes.Fill(g, box, L.S(3), p.Brand, p.BrandEdge);
            TextRenderer.DrawText(g, _items[i], on ? L.T.BodyStrong : L.T.Body, box, on ? p.OnBrand : p.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (on && Focused && ShowFocusCues)
                using (var pen = new Pen(p.Text, L.S(2)))
                    g.DrawRectangle(pen, Rectangle.Inflate(box, L.S(1), L.S(1)));
            x += box.Width;
        }
    }

    private void Choose(int i)
    {
        if (i == _selected) return;
        Selected = i;
        Chosen?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var hit = _boxes.FindIndex(b => b.Contains(e.Location));
        if (hit >= 0) Choose(hit);
        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Right) Choose(Math.Min(_selected + 1, _items.Length - 1));
        if (e.KeyCode == Keys.Left) Choose(Math.Max(_selected - 1, 0));
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>
/// A rounded surface on the page: a card. Children sit on its fill, so the layout gives them
/// that colour as their background.
/// </summary>
internal class Surface : Panel
{
    public Surface(Look look)
    {
        L = look;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
    }

    protected Look L { get; }

    /// <summary>8 for a card that stands alone, 4 for a row among rows — PowerToys and Settings do the same.</summary>
    public int Radius { get; set; } = 8;

    public virtual Color Fill => L.P.Card;

    public virtual Color? Border => L.P.Line;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? L.P.Page);
        Shapes.Fill(e.Graphics, ClientRectangle, L.S(Radius), Fill, Border);
    }

    /// <summary>Gives every child the card's colour, so nothing draws a square patch on it.</summary>
    public virtual void Tint()
    {
        BackColor = Fill;
        foreach (Control c in Controls) c.BackColor = Fill;
    }
}

/// <summary>The row of tabs under the title bar: Now and Settings. A pill under the selected one.</summary>
internal sealed class SelectorBar : Painted
{
    private readonly string[] _items;
    private readonly List<Rectangle> _boxes = [];
    private int _selected;

    public SelectorBar(Look look, params string[] items) : base(look)
    {
        _items = items;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTabList;
        AccessibleName = "Pages";
        Cursor = Cursors.Hand;
    }

    public event EventHandler? SelectionChanged;

    public int Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            AccessibleDescription = _items[value];
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        _boxes.Clear();
        var x = 0;
        for (var i = 0; i < _items.Length; i++)
        {
            var font = i == _selected ? L.T.BodyStrong : L.T.Body;
            var w = TextRenderer.MeasureText(_items[i], L.T.BodyStrong, Size.Empty, TextFormatFlags.NoPadding).Width + L.S(24);
            var box = new Rectangle(x, 0, w, Height);
            _boxes.Add(box);
            TextRenderer.DrawText(g, _items[i], font, new Rectangle(box.X, 0, box.Width, Height - L.S(8)),
                i == _selected ? p.Text : p.Text2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (i == _selected)
            {
                var pill = new Rectangle(box.X + box.Width / 2 - L.S(8), Height - L.S(7), L.S(16), L.S(3));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = Shapes.Rounded(pill, L.S(1));
                using var brush = new SolidBrush(p.BrandInk);
                g.FillPath(brush, path);
                g.SmoothingMode = SmoothingMode.None;
                if (Focused && ShowFocusCues)
                    using (var pen = new Pen(p.Text, L.S(2)))
                        g.DrawRectangle(pen, Rectangle.Inflate(box, -L.S(2), -L.S(2)));
            }
            x += w + L.S(4);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var hit = _boxes.FindIndex(b => b.Contains(e.Location));
        if (hit >= 0) Selected = hit;
        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Right) Selected = (_selected + 1) % _items.Length;
        if (e.KeyCode == Keys.Left) Selected = (_selected + _items.Length - 1) % _items.Length;
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}
