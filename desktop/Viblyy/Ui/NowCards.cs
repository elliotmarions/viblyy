using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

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
