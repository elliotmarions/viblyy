using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// One number on the Now page, large, with its unit small beside it and what it counts under
/// it: Wispr Flow's "26.4K total words", for answers, quiet and days in a row.
/// </summary>
internal sealed class StatTile : Surface
{
    public StatTile(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.StaticText;
    }

    public WindowText.Stat Stat { get; set; } = new("", "", "");

    public int Natural => L.S(16) + L.T.Title.Height + L.S(2) + L.T.Caption.Height + L.S(16);

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var x = L.S(20);
        var y = L.S(16);
        AccessibleName = $"{Stat.Value} {Stat.Unit} {Stat.Label}".Replace("  ", " ");
        TextRenderer.DrawText(g, Stat.Value, L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        if (Stat.Unit.Length > 0)
        {
            var w = TextRenderer.MeasureText(Stat.Value, L.T.Title, Size.Empty, TextFormatFlags.NoPadding).Width;
            // On the number's baseline, as the header sets "for 38 s" beside its title.
            var baseline = y + (int)(L.T.Title.Height * 0.78f) - (int)(L.T.Body.Height * 0.78f);
            TextRenderer.DrawText(g, Stat.Unit, L.T.Body, new Point(x + w + L.S(4), baseline), p.Text2, TextFormatFlags.NoPadding);
        }
        TextRenderer.DrawText(g, Stat.Label, L.T.Caption, new Rectangle(x, y + L.T.Title.Height + L.S(2), Width - x - L.S(12), L.T.Caption.Height),
            p.Text2, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}

/// <summary>
/// The one next step, at the top of the Now page: what it is, a sentence, the button that
/// does it, and a cross that closes it for good (<see cref="Tips"/>).
/// </summary>
internal sealed class TipCard : Surface
{
    private readonly FluentButton _action;
    private readonly FluentButton _close;

    public TipCard(Look look, Action<Tip> act, Action<Tip> close) : base(look)
    {
        Radius = 8;
        _action = new FluentButton(look, "", ButtonKind.Primary);
        _action.Click += (_, _) => { if (Tip is { } t) act(t); };
        _close = new FluentButton(look, "", ButtonKind.Subtle, Glyph.Close) { AccessibleName = "Close this suggestion" };
        _close.Click += (_, _) => { if (Tip is { } t) close(t); };
        Controls.AddRange([_action, _close]);
        AccessibleRole = AccessibleRole.Grouping;
    }

    public Tip? Tip { get; private set; }

    public void Show(Tip tip)
    {
        Tip = tip;
        _action.Text = WindowText.TipAction(tip);
        AccessibleName = $"{WindowText.TipTitle(tip)} {WindowText.TipBody(tip)}";
        PerformLayout();
        Invalidate();
    }

    public override Color Fill => L.P.InfoBack;

    public override Color? Border => null;

    private IReadOnlyList<Run> Runs() => Tip is not { } t ? [] :
    [
        new Run(WindowText.TipTitle(t) + " ", L.T.BodyStrong, L.P.Text),
        new Run(WindowText.TipBody(t), L.T.Body, L.P.Text),
    ];

    private int TextX => L.S(16 + 20 + 12);

    private int TextWidth(int width) => width - TextX - L.S(16) - _action.Natural.Width - L.S(8) - L.S(32) - L.S(12);

    public int HeightFor(int width) => Math.Max(L.S(56), Rich.Measure(Runs(), TextWidth(width)).Height + L.S(32));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var close = new Size(L.S(32), L.S(32));
        _close.Bounds = new Rectangle(Width - L.S(12) - close.Width, (Height - close.Height) / 2, close.Width, close.Height);
        var size = _action.Natural;
        _action.Bounds = new Rectangle(_close.Left - L.S(8) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var runs = Runs();
        Shapes.Glyph(e.Graphics, Glyph.Info, L.T.Icons, L.P.InfoInk, new Rectangle(L.S(16), 0, L.S(20), Height));
        var w = TextWidth(Width);
        var h = Rich.Measure(runs, w).Height;
        Rich.Draw(e.Graphics, runs, w, new Point(TextX, (Height - h) / 2));
    }
}

/// <summary>One answer on today's list: when, who, and how long the music stayed down.</summary>
internal sealed class DipRow : Surface
{
    public DipRow(Look look) : base(look)
    {
        Radius = 4;
        AccessibleRole = AccessibleRole.ListItem;
    }

    public string At { get; set; } = "";
    public string Who { get; set; } = "";
    public string Length { get; set; } = "";
    public bool Now { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        AccessibleName = $"{At}, {Who}, {Length}";
        var y = (Height - L.T.Body.Height) / 2;
        var atW = TextRenderer.MeasureText("00:00", L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, At, L.T.Body, new Point(L.S(16), y), p.Text3, TextFormatFlags.NoPadding);

        var lengthW = TextRenderer.MeasureText(Length, L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
        var lx = Width - L.S(16) - lengthW;
        TextRenderer.DrawText(g, Length, Now ? L.T.BodyStrong : L.T.Body, new Point(lx, y), Now ? p.Text : p.Text2, TextFormatFlags.NoPadding);
        if (Now)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(p.BrandInk))
                g.FillEllipse(dot, lx - L.S(16), Height / 2 - L.S(4), L.S(8), L.S(8));
            g.SmoothingMode = SmoothingMode.None;
            lx -= L.S(16);
        }

        var wx = L.S(16) + atW + L.S(16);
        TextRenderer.DrawText(g, Who, L.T.BodyStrong, new Rectangle(wx, y, lx - L.S(16) - wx, L.T.Body.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}
