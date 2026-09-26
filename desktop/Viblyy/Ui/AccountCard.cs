namespace Viblyy.Ui;

/// <summary>What the account card shows, taken from <see cref="Account"/> each time the window refreshes.</summary>
internal sealed record AccountView(AccountStatus Status, string? Email, bool Waiting, bool Busy, string? Problem)
{
    public static readonly AccountView NotRequired = new(AccountStatus.NotRequired, null, false, false, null);

    /// <summary>The card stands in for the page: nothing else on Now works until this is settled.</summary>
    public bool Blocks => Status is AccountStatus.SignedOut or AccountStatus.NeedsCheck;
}

/// <summary>
/// Sign in, as Wispr Flow asks for it: a card that says what the account is, and one button
/// that opens the browser. The browser hands the code back through <c>viblyy://</c>; "Paste
/// code" is the way back when that link cannot open the app (docs/accounts.md, "The way back").
///
/// Drawn like the setup's cards: 32 px inside, the title in the Title style, a sentence under
/// it, the buttons, and one line that says where the sign-in stands.
/// </summary>
internal sealed class AccountCard : Surface
{
    private readonly FluentButton _signIn, _paste;
    private AccountView _view = AccountView.NotRequired;
    private int _textWidth;

    public AccountCard(Look look, Action signIn, Action paste) : base(look)
    {
        Radius = 8;
        AccessibleRole = AccessibleRole.Grouping;
        _signIn = new FluentButton(look, "", ButtonKind.Primary);
        _signIn.Click += (_, _) => signIn();
        _paste = new FluentButton(look, WindowText.AccountPaste);
        _paste.Click += (_, _) => paste();
        Controls.AddRange([_signIn, _paste]);
    }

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

    private string Progress => WindowText.AccountProgress(_view.Waiting, _view.Busy, _view.Problem);

    // 60 characters of body text at most, as Windows' typography asks of prose.
    private int TextWidth(int width) => Math.Min(width - L.S(32) * 2, L.S(560));

    public int HeightFor(int width) => Arrange(width, apply: false);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange(Width, apply: true);
        Tint();
    }

    private int Arrange(int width, bool apply)
    {
        var S = L.S;
        var pad = S(32);
        var textW = TextWidth(width);
        var y = pad + L.T.Title.Height + S(8);
        y += Rich.Measure([new Run(WindowText.AccountBody(_view.Status), L.T.Body, L.P.Text2)], textW).Height + S(8);
        y += Rich.Measure([new Run(WindowText.AccountWays, L.T.Caption, L.P.Text3)], textW).Height + S(24);
        if (apply)
        {
            _textWidth = textW;
            var sign = _signIn.Natural;
            _signIn.Bounds = new Rectangle(pad, y, sign.Width, sign.Height);
            var paste = _paste.Natural;
            _paste.Bounds = new Rectangle(_signIn.Right + S(8), y, paste.Width, paste.Height);
        }
        y += S(32);
        if (Progress.Length > 0) y += S(16) + Rich.Measure([new Run(Progress, L.T.Caption, L.P.Text2)], textW).Height;
        return y + pad;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var S = L.S;
        var x = S(32);
        var y = S(32);
        TextRenderer.DrawText(g, WindowText.AccountTitle(_view.Status), L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Title.Height + S(8);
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
