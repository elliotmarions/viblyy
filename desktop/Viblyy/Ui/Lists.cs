using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// The sessions Viblyy follows, in one card on the right of the Now page: a row each
/// (<see cref="SessionRow"/>), under the card's own heading. The window lays the rows out and
/// says how many did not fit; the card draws the heading, the lines, and what stands there
/// before any session has been seen.
/// </summary>
internal sealed class FollowingCard : Surface
{
    /// <summary>A row's height, in the window's units.</summary>
    public const int Row = 56;

    private readonly Func<string> _hint;

    public FollowingCard(Look look, Func<string> hint) : base(look)
    {
        _hint = hint;
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "Following";
    }

    /// <summary>No session yet: the card says how one begins.</summary>
    public bool Empty { get; set; }

    /// <summary>How many sessions there was no room for.</summary>
    public int Hidden { get; set; }

    /// <summary>The heading's height, down to the line under it.</summary>
    public int Head => L.S(12) + L.T.BodyStrong.Height + L.S(12);

    /// <summary>What stands under the rows: the count of the hidden ones, or a little air.</summary>
    public int Foot => Hidden > 0 ? L.S(8) + L.T.Caption.Height + L.S(12) : L.S(4);

    public int HeightFor(int rows) => Head + Math.Max(1, rows) * L.S(Row) + Foot;

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        Lists.Heading(g, L, "Following", _hint(), Width, Head);

        if (Empty)
        {
            var x = L.S(16);
            var top = Head + (L.S(Row) - L.T.BodyStrong.Height - L.T.Caption.Height) / 2;
            TextRenderer.DrawText(g, "No session yet", L.T.BodyStrong, new Point(x, top), p.Text, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Start Claude Code, or send a message in Claude Desktop.", L.T.Caption,
                new Rectangle(x, top + L.T.BodyStrong.Height, Width - x * 2, L.T.Caption.Height), p.Text3,
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
        if (Hidden > 0)
            TextRenderer.DrawText(g, WindowText.More(Hidden), L.T.Caption, new Point(L.S(16), Height - L.S(12) - L.T.Caption.Height), p.Text3, TextFormatFlags.NoPadding);
    }
}

/// <summary>
/// Today's answers, the latest first, in the card under the sessions: when, who, and how long
/// the music stayed down. As many rows as the card has room for, then "and 12 earlier"; the
/// card takes what is left of the window's height, so its foot is the page's.
/// </summary>
internal sealed class TodayCard : Surface
{
    private const int Row = 40;

    public TodayCard(Look look) : base(look)
    {
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "Today";
    }

    public IReadOnlyList<Dip> Dips { get; set; } = [];
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;
    public string Hint { get; set; } = "";

    private int Head => L.S(12) + L.T.BodyStrong.Height + L.S(12);

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var head = Head;
        Lists.Heading(g, L, "Today", Hint, Width, head);

        var x = L.S(16);
        if (Dips.Count == 0)
        {
            TextRenderer.DrawText(g, WindowText.NoAnswersYet, L.T.Caption, new Point(x, head + L.S(12)), p.Text3, TextFormatFlags.NoPadding);
            AccessibleDescription = WindowText.NoAnswersYet;
            return;
        }

        var row = L.S(Row);
        var foot = L.S(8) + L.T.Caption.Height + L.S(12);
        var room = Height - head - L.S(4);
        var fit = Math.Max(0, room / row);
        if (Dips.Count > fit) fit = Math.Max(0, (room - foot) / row);
        var shown = Math.Min(Dips.Count, fit);
        var mode = Prefs.ReadMode();
        var atW = TextRenderer.MeasureText("00:00", L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;

        for (var i = 0; i < shown; i++)
        {
            var d = Dips[i];
            var top = head + i * row;
            if (i > 0) using (var rule = new Pen(p.Line)) g.DrawLine(rule, x, top, Width - x, top);
            var y = top + (row - L.T.Body.Height) / 2;
            TextRenderer.DrawText(g, WindowText.At(d.Start, TimeZoneInfo.Local), L.T.Body, new Point(x, y), p.Text3, TextFormatFlags.NoPadding);

            var open = d.End is null;
            var length = WindowText.DipLength(d, Now, mode);
            var lengthW = TextRenderer.MeasureText(length, open ? L.T.BodyStrong : L.T.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
            var lx = Width - x - lengthW;
            TextRenderer.DrawText(g, length, open ? L.T.BodyStrong : L.T.Body, new Point(lx, y), open ? p.Text : p.Text2, TextFormatFlags.NoPadding);
            if (open)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var dot = new SolidBrush(p.BrandInk))
                    g.FillEllipse(dot, lx - L.S(16), top + row / 2 - L.S(4), L.S(8), L.S(8));
                g.SmoothingMode = SmoothingMode.None;
                lx -= L.S(16);
            }

            var wx = x + atW + L.S(16);
            TextRenderer.DrawText(g, d.Who, L.T.BodyStrong, new Rectangle(wx, y, Math.Max(0, lx - L.S(16) - wx), L.T.Body.Height), p.Text,
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        var earlier = Dips.Count - shown;
        if (earlier > 0)
            TextRenderer.DrawText(g, WindowText.Earlier(earlier), L.T.Caption, new Point(x, Height - L.S(12) - L.T.Caption.Height), p.Text3, TextFormatFlags.NoPadding);
        AccessibleDescription = string.Join("; ", Dips.Take(shown).Select(d => $"{WindowText.At(d.Start, TimeZoneInfo.Local)}, {d.Who}, {WindowText.DipLength(d, Now, mode)}"));
    }
}

internal static class Lists
{
    /// <summary>A card's own heading: its name in semibold, a hint on the right in small type, and a line under both.</summary>
    public static void Heading(Graphics g, Look look, string title, string hint, int width, int height)
    {
        var p = look.P;
        var x = look.S(16);
        TextRenderer.DrawText(g, title, look.T.BodyStrong, new Point(x, look.S(12)), p.Text, TextFormatFlags.NoPadding);
        if (hint.Length > 0)
        {
            var titleW = TextRenderer.MeasureText(title, look.T.BodyStrong, Size.Empty, TextFormatFlags.NoPadding).Width;
            var room = width - x * 2 - titleW - look.S(12);
            var hintW = Math.Min(room, TextRenderer.MeasureText(hint, look.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width);
            if (hintW > 0)
                TextRenderer.DrawText(g, hint, look.T.Caption,
                    new Rectangle(width - x - hintW, look.S(12) + look.T.BodyStrong.Height - look.T.Caption.Height - look.S(1), hintW, look.T.Caption.Height), p.Text3,
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
        using var line = new Pen(p.Line);
        g.DrawLine(line, 1, height - 1, width - 2, height - 1);
    }
}
