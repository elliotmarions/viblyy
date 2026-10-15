namespace Viblyy.Ui;

/// <summary>What the account card shows, taken from <see cref="Account"/> each time the window refreshes.</summary>
internal sealed record AccountView(AccountStatus Status, string? Email, bool Waiting, bool Busy, string? Problem)
{
    public static readonly AccountView NotRequired = new(AccountStatus.NotRequired, null, false, false, null);

    /// <summary>The card stands in for the page: nothing else on Now works until this is settled.</summary>
    public bool Blocks => Status is AccountStatus.SignedOut or AccountStatus.NeedsCheck;
}

/// <summary>
/// Sign in, as Wispr Flow asks for it: what the account is, and one button that opens the
/// browser. The browser hands the code back through <c>viblyy://</c>; "Paste code" is the
/// way back when that link cannot open the app (docs/accounts.md, "The way back").
///
/// Since 2026-10-11 it is laid out as the setup's welcome, which comes after it
/// (<see cref="Cover"/>): the mark, the title, a sentence under it, the buttons and one line
/// that says where the sign-in stands, in the card on the left; and on the right what is
/// being signed in to, happening (<see cref="DemoStage"/>). It is a page and not a card:
/// its fill is the page's, and it has no line.
/// </summary>
internal sealed class AccountCard : Surface
{
    private readonly FluentButton _signIn, _paste;
    private readonly DemoStage _demo;
    private AccountView _view = AccountView.NotRequired;
    private Rectangle _card;
    private int _textTop, _textWidth;

    public AccountCard(Look look, Action signIn, Action paste) : base(look)
    {
        AccessibleRole = AccessibleRole.Grouping;
        _signIn = new FluentButton(look, "", ButtonKind.Cover);
        _signIn.Click += (_, _) => signIn();
        _paste = new FluentButton(look, WindowText.AccountPaste);
        _paste.Click += (_, _) => paste();
        _demo = new DemoStage(look);
        Controls.AddRange([_signIn, _paste, _demo]);
    }

    public override Color Fill => L.P.Page;

    public override Color? Border => null;

    public void Show(AccountView view)
    {
        _view = view;
        _signIn.Text = WindowText.AccountButton(view.Status);
        _signIn.Enabled = _paste.Enabled = !view.Busy;
        // A code only comes back for a sign-in; a check needs nothing pasted.
        _paste.Visible = view.Status == AccountStatus.SignedOut;
        AccessibleName = $"{WindowText.AccountTitle(view.Status)} {WindowText.AccountBody(view.Status)}";
        PerformLayout();
        Invalidate();
    }

    private string[] Title => [WindowText.AccountTitle(_view.Status)];

    private string Progress => WindowText.AccountProgress(_view.Waiting, _view.Busy, _view.Problem);

    private int Tall(string text, Font font) => Rich.Measure([new Run(text, font, L.P.Text2)], _textWidth).Height;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var S = L.S;
        var (left, right) = Cover.Columns(L, Width, Height);
        _card = left;
        _demo.Bounds = right;
        var pad = S(Cover.Pad);
        // 60 characters of body text at most, as Windows' typography asks of prose.
        _textWidth = Math.Min(left.Width - pad * 2, S(560));

        // The title, the two sentences and the buttons, in the middle of what is under the mark.
        var words = Cover.HeadingHeight(L, Title, _textWidth) + S(12) + Tall(WindowText.AccountBody(_view.Status), L.T.Body) + S(8) + Tall(WindowText.AccountWays, L.T.Caption);
        var sign = _signIn.Natural;
        var block = words + S(28) + sign.Height + (Progress.Length > 0 ? S(16) + Tall(Progress, L.T.Caption) : 0);
        _textTop = Math.Max(pad + S(36) + S(24), (Height - block) / 2);
        var y = _textTop + words + S(28);
        _signIn.Bounds = new Rectangle(pad, y, sign.Width, sign.Height);
        var paste = _paste.Natural;
        _paste.Bounds = new Rectangle(_signIn.Right + S(12), y + (sign.Height - paste.Height) / 2, paste.Width, paste.Height);
        Tint();
    }

    /// <summary>The buttons stand on the card, whose colour fades, and take the colour it has where they are.</summary>
    public override void Tint()
    {
        base.Tint();
        foreach (var button in new[] { _signIn, _paste })
            button.BackColor = Cover.ColorAt(L.P, _card, new Point(button.Left + button.Width / 2, button.Top + button.Height / 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var S = L.S;
        Cover.Paint(g, L, _card);
        var x = S(Cover.Pad);
        var y = _textTop;
        Cover.Heading(g, L, Title, new Point(x, y), _textWidth);
        y += Cover.HeadingHeight(L, Title, _textWidth) + S(12);
        y += Draw(g, WindowText.AccountBody(_view.Status), L.T.Body, p.Text2, x, y) + S(8);
        Draw(g, WindowText.AccountWays, L.T.Caption, p.Text3, x, y);
        if (Progress.Length > 0)
            Draw(g, Progress, L.T.Caption, _view.Problem is null ? p.Text2 : p.Warn, x, _signIn.Bottom + S(16));
    }

    private int Draw(Graphics g, string text, Font font, Color color, int x, int y)
    {
        var runs = new[] { new Run(text, font, color) };
        Rich.Draw(g, runs, _textWidth, new Point(x, y));
        return Rich.Measure(runs, _textWidth).Height;
    }
}
