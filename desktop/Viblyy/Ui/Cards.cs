using System.Drawing.Drawing2D;
using Viblyy.Audio;

namespace Viblyy.Ui;

/// <summary>
/// One session in the Following card: where it runs, which folder, and what it is doing.
/// Hovering shows the button that makes it the only session that moves the music, in the
/// place of what it is doing: the card is half the window wide, with room for one of the two.
/// </summary>
internal sealed class SessionRow : Surface
{
    private readonly FluentButton _only;
    private bool _hover;

    public SessionRow(Look look, Action<SessionRow> follow) : base(look)
    {
        Radius = 0;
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

    /// <summary>A line over the row: every row but the first, which stands under the card's own.</summary>
    public bool Ruled { get; set; }

    public override Color Fill => _hover ? L.P.CardHover : L.P.Card;

    public override Color? Border => null;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = _only.Natural;
        _only.Bounds = new Rectangle(Width - L.S(16) - size.Width, (Height - size.Height) / 2, size.Width, size.Height);
        Tint();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Session is not { } s) return;
        var p = L.P;
        var g = e.Graphics;
        if (Ruled) using (var rule = new Pen(p.Line)) g.DrawLine(rule, 0, 0, Width, 0);
        var tile = new Rectangle(L.S(16), (Height - L.S(32)) / 2, L.S(32), L.S(32));
        Shapes.Fill(g, tile, L.S(4), p.ClaudeSoft);
        Shapes.Glyph(g, Glyph.For(s), L.T.Icons, p.Claude, tile);

        var status = WindowText.Phase(s.Phase);
        var statusW = TextRenderer.MeasureText(status, L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
        var sx = Width - L.S(16) - statusW;

        var textX = tile.Right + L.S(12);
        var name = TrayText.Name(s);
        var nameH = L.T.BodyStrong.Height;
        var top = (Height - nameH - L.T.Caption.Height) / 2;
        var textW = Math.Max(0, (_hover ? _only.Left : sx - L.S(16)) - textX - L.S(12));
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
        // The button stands where the status does while the row is pointed at.
        if (_hover) return;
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

/// <summary>
/// What was turned down: a name to show and the program's own icon, or a tab's favicon, when
/// there is one; otherwise the music note. <see cref="Side"/> says who named it (<see cref="NowPlaying"/>).
/// </summary>
internal sealed record PlayerInfo(string Name, Image? Icon, NowPlaying.Side Side = NowPlaying.Side.Programs)
{
    /// <summary>The program behind it, for asking again what it plays. Null for the tabs: they are the extension's to name.</summary>
    public AudioSource? Source { get; init; }

    /// <summary>What the player says it is playing (<see cref="MediaControls.TrackAsync"/>), when it says.</summary>
    public string? Title { get; init; }
    public string? Artist { get; init; }

    /// <summary>The track's cover, when the player gives one. Without it the window draws its own box.</summary>
    public Image? Cover { get; init; }

    /// <summary>
    /// A browser that plays with no extension linked (<see cref="AppHost.Unlinked"/>): named
    /// because it is what is heard, never turned down. The window shows it at its own volume
    /// and says why, so it does not read as music Viblyy holds.
    /// </summary>
    public bool OutOfReach { get; init; }
}
