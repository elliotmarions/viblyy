using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// One answer among a few, drawn as a card: Windows 11's selection card. A glyph or a small
/// picture, a name, a line under it, and a tick in the corner once chosen. Several can be on
/// (<see cref="Multi"/>, a check box to a screen reader) or one of them (a radio button).
/// </summary>
internal sealed class ChoiceTile : Surface
{
    private readonly string? _glyph;
    private readonly string _title;
    private readonly Func<string> _detail;
    private readonly Action<Graphics, Rectangle, bool>? _picture;
    private bool _checked, _hover;

    public ChoiceTile(Look look, string title, Func<string> detail, string? glyph = null,
        Action<Graphics, Rectangle, bool>? picture = null, bool multi = false) : base(look)
    {
        _title = title;
        _detail = detail;
        _glyph = glyph;
        _picture = picture;
        Multi = multi;
        Radius = 8;
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = multi ? AccessibleRole.CheckButton : AccessibleRole.RadioButton;
        AccessibleName = title;
        AccessibleDescription = "Not selected";
    }

    public bool Multi { get; }

    /// <summary>Raised by a click or a key, never by setting <see cref="Checked"/> from code.</summary>
    public event EventHandler? Chosen;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            AccessibleDescription = value ? "Selected" : "Not selected";
            Tint();
            Invalidate();
        }
    }

    public override Color Fill => _checked
        ? Shapes.Mix(L.P.Card, L.P.BrandInk, L.P.IsDark ? 0.10f : 0.05f)
        : _hover ? L.P.CardHover : L.P.Card;

    public override Color? Border => _checked ? null : L.P.Line;

    private int PictureHeight => _picture is null ? L.S(32) : L.S(56);

    public int HeightFor(int width)
    {
        var textW = width - L.S(16) * 2;
        var detail = Rich.Measure([new Run(_detail(), L.T.Caption, L.P.Text2)], textW).Height;
        return L.S(16) + PictureHeight + L.S(12) + L.T.BodyStrong.Height + L.S(2) + detail + L.S(16);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var pad = L.S(16);

        if (_checked)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var inset = L.S(1);
            using var path = Shapes.Rounded(new Rectangle(inset, inset, Width - inset * 2 - 1, Height - inset * 2 - 1), L.S(Radius));
            using var pen = new Pen(p.BrandInk, L.S(2));
            g.DrawPath(pen, path);
            g.SmoothingMode = SmoothingMode.None;
        }

        var mark = new Rectangle(Width - pad - L.S(20), pad, L.S(20), L.S(20));
        if (_picture is not null)
            _picture(g, new Rectangle(pad, pad, mark.X - L.S(12) - pad, PictureHeight), _checked);
        else if (_glyph is not null)
        {
            var tile = new Rectangle(pad, pad, L.S(32), L.S(32));
            Shapes.Fill(g, tile, L.S(4), p.ClaudeSoft);
            Shapes.Glyph(g, _glyph, L.T.Icons, p.Claude, tile);
        }
        DrawMark(g, mark);

        var y = pad + PictureHeight + L.S(12);
        var textW = Width - pad * 2;
        TextRenderer.DrawText(g, _title, L.T.BodyStrong, new Rectangle(pad, y, textW, L.T.BodyStrong.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        Rich.Draw(g, [new Run(_detail(), L.T.Caption, p.Text2)], textW, new Point(pad, y + L.T.BodyStrong.Height + L.S(2)));

        if (Focused && ShowFocusCues)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Shapes.Rounded(new Rectangle(L.S(3), L.S(3), Width - L.S(6) - 1, Height - L.S(6) - 1), L.S(Radius - 2));
            using var pen = new Pen(p.Text, L.S(2));
            g.DrawPath(pen, path);
            g.SmoothingMode = SmoothingMode.None;
        }
    }

    // A tick in a filled circle once chosen, an empty ring before: the one sign of the choice
    // that does not depend on seeing the border's colour.
    private void DrawMark(Graphics g, Rectangle r)
    {
        var p = L.P;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // A square for several (a check box), a circle for one of them (a radio button).
        using var shape = Multi ? Shapes.Rounded(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), L.S(4)) : new GraphicsPath();
        if (!Multi) shape.AddEllipse(r.X, r.Y, r.Width - 1, r.Height - 1);
        if (_checked)
        {
            using var fill = new SolidBrush(p.IsDark ? p.BrandInk : p.Brand);
            g.FillPath(fill, shape);
            g.SmoothingMode = SmoothingMode.None;
            Shapes.Glyph(g, Glyph.Check, L.T.SmallIcons, p.IsDark ? p.Page : p.OnBrand, r);
        }
        else
        {
            using var ring = new Pen(p.Text3, L.S(1));
            g.DrawPath(ring, shape);
            g.SmoothingMode = SmoothingMode.None;
        }
    }

    protected override void OnClick(EventArgs e)
    {
        Focus();
        Choose();
        base.OnClick(e);
    }

    private void Choose()
    {
        // A radio button is not unchosen by choosing it again.
        if (Multi) Checked = !Checked;
        else if (!Checked) Checked = true;
        else return;
        Chosen?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) Choose();
        base.OnKeyUp(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Tint(); Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Tint(); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}

/// <summary>
/// The first start, in the window: the welcome, where Claude is used, when and how the music
/// goes down, connecting what needs it, and the music really going down once. The steps and
/// which of them are shown are <see cref="Setup"/>'s; this card draws them.
///
/// Every choice is saved the moment it is made, so a setup left halfway still counts, and the
/// last step is proved by the music itself rather than by a tour of Settings.
/// </summary>
internal sealed class SetupCard : Surface
{
    private readonly WindowActions _do;
    private readonly Action _relayout;
    private readonly Action<SetupUses?> _finish;

    private SetupStep _step = SetupStep.Welcome;
    private SetupUses _uses = SetupUses.None;
    private DateTimeOffset _tryFrom;
    private bool _claudeSeen, _tried;
    private WindowState? _last;

    private readonly FluentButton _next, _back, _skip;
    private readonly ChoiceTile _code, _desktop, _browser;
    private readonly ChoiceTile _whenDone, _asArrives;
    private readonly ChoiceTile _turnDown, _pause;
    private readonly FluentButton _connect;
    private readonly ToggleSwitch _autostartSwitch;
    private readonly SettingRow _codeRow, _desktopRow, _browserRow, _autostartRow;

    // Where OnLayout put the texts, for OnPaint to draw them.
    private int _textTop, _contentTop, _textWidth;
    private Rectangle _picture;

    /// <summary>How long the last step waits before it says what usually stands in the way.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(45);

    public SetupCard(Look look, WindowActions actions, Action relayout, Action<SetupUses?> finish) : base(look)
    {
        _do = actions;
        _relayout = relayout;
        _finish = finish;
        Radius = 8;
        AccessibleRole = AccessibleRole.Grouping;

        _next = new FluentButton(look, "", ButtonKind.Primary);
        _next.Click += (_, _) => Forward();
        _back = new FluentButton(look, "Back");
        _back.Click += (_, _) => Go(Setup.Previous(_step, _uses));
        _skip = new FluentButton(look, "Skip setup", ButtonKind.Subtle);
        _skip.Click += (_, _) => _finish(_step == SetupStep.Welcome ? null : _uses);

        _code = new ChoiceTile(look, WindowText.ClaudeCode, () => WindowText.WhereCode, Glyph.Terminal, multi: true);
        _desktop = new ChoiceTile(look, WindowText.ClaudeDesktop, () => WindowText.WhereDesktop, Glyph.Chat, multi: true);
        _browser = new ChoiceTile(look, WindowText.ClaudeInChrome, () => WindowText.WhereBrowser, Glyph.Globe, multi: true);
        foreach (var tile in new[] { _code, _desktop, _browser })
            tile.Chosen += (_, _) =>
            {
                _uses = new SetupUses(_code.Checked, _desktop.Checked, _browser.Checked);
                ShowStep();
            };

        _whenDone = new ChoiceTile(look, WindowText.WhenDone, () => WindowText.WhenDoneDetail, picture: (g, r, on) => DrawWhen(g, r, on, early: false));
        _asArrives = new ChoiceTile(look, WindowText.WhenArrives, () => WindowText.WhenArrivesDetail, picture: (g, r, on) => DrawWhen(g, r, on, early: true));
        _whenDone.Chosen += (_, _) => ChooseWhen(DuckAt.WhenDone);
        _asArrives.Chosen += (_, _) => ChooseWhen(DuckAt.AsItArrives);

        _turnDown = new ChoiceTile(look, WindowText.WhatDown, () => WindowText.WhatDownDetail(Prefs.ReadDuckLevel()), picture: (g, r, on) => DrawWhat(g, r, on, pause: false));
        _pause = new ChoiceTile(look, WindowText.WhatPause, () => WindowText.WhatPauseDetail, picture: (g, r, on) => DrawWhat(g, r, on, pause: true));
        _turnDown.Chosen += (_, _) => ChooseWhat(MusicMode.TurnDown);
        _pause.Chosen += (_, _) => ChooseWhat(MusicMode.Pause);

        _connect = new FluentButton(look, "Connect", ButtonKind.Primary);
        _connect.Click += (_, _) => { if (_last?.HooksInstalled != true) _do.ConnectHooks(); };
        _codeRow = new SettingRow(look, Glyph.Terminal, WindowText.ClaudeCode,
            () => _last?.HooksInstalled == true ? ("Connected", true) : (WindowText.ConnectHint, false), _connect);
        _desktopRow = new SettingRow(look, Glyph.Chat, WindowText.ClaudeDesktop,
            () => DesktopRow(), null);
        _browserRow = new SettingRow(look, Glyph.Globe, WindowText.BrowserMusic,
            () => (WindowText.BrowserHint(_last?.BrowserLinked == true), _last?.BrowserLinked == true),
            new TextBlock(look, () => [new Run(WindowText.BrowserStatus(_last?.BrowserLinked == true), L.T.Body,
                _last?.BrowserLinked == true ? L.P.Ok : L.P.Text2)]));
        _autostartSwitch = new ToggleSwitch(look, "Start with Windows");
        _autostartSwitch.Toggled += (_, _) => _do.SetAutostart(_autostartSwitch.Checked);
        _autostartRow = new SettingRow(look, Glyph.Power, "Start with Windows", () => (WindowText.AutostartHint, false), _autostartSwitch);

        Controls.AddRange([_next, _back, _skip, _code, _desktop, _browser, _whenDone, _asArrives, _turnDown, _pause,
            _codeRow, _desktopRow, _browserRow, _autostartRow]);
        ShowStep();
    }

    public SetupStep Step => _step;

    /// <summary>The app's latest state, once a second while the window is open.</summary>
    public void Refresh(WindowState state)
    {
        _last = state;
        _autostartSwitch.Checked = state.AutostartOn;
        _connect.Text = state.HooksInstalled ? "Connected" : "Connect";
        _connect.Kind = state.HooksInstalled ? ButtonKind.Subtle : ButtonKind.Primary;
        _connect.Enabled = !state.HooksInstalled;

        if (_step == SetupStep.Try)
        {
            // Once seen, each stays ticked: the music coming back up at the next send is not a failure.
            var tried = _tried || Setup.Tried(state.Dips, _tryFrom);
            var claude = _claudeSeen || tried || state.View.Sessions.Any(s => s.LastSeen >= _tryFrom);
            if (claude != _claudeSeen || tried != _tried)
            {
                _claudeSeen = claude;
                _tried = tried;
                ShowStep();
                return;
            }
        }
        foreach (Control c in Controls) c.Invalidate();
        Invalidate();
    }

    private void Forward()
    {
        if (_step == SetupStep.Try) { _finish(_uses); return; }
        if (_step == SetupStep.Where && !_uses.Any) return;
        Go(Setup.Next(_step, _uses));
    }

    private void Go(SetupStep step)
    {
        if (step == _step) return;
        _step = step;
        if (step == SetupStep.Try)
        {
            _tryFrom = DateTimeOffset.Now;
            _claudeSeen = _tried = false;
        }
        ShowStep();
        First()?.Focus();
    }

    /// <summary>The first thing to act on in a step, so the keyboard lands where the eye does.</summary>
    private Control? First() => _step switch
    {
        SetupStep.Where => _code,
        SetupStep.When => _whenDone.Checked ? _whenDone : _asArrives,
        SetupStep.What => _turnDown.Checked ? _turnDown : _pause,
        _ => _next,
    };

    private void ChooseWhen(DuckAt at)
    {
        _whenDone.Checked = at == DuckAt.WhenDone;
        _asArrives.Checked = at == DuckAt.AsItArrives;
        _do.SetDuckAt(at);
    }

    private void ChooseWhat(MusicMode mode)
    {
        _turnDown.Checked = mode == MusicMode.TurnDown;
        _pause.Checked = mode == MusicMode.Pause;
        _do.SetMode(mode);
    }

    private DuckAt CurrentDuckAt => _last?.View.DuckAt ?? Prefs.ReadDuckAt();

    /// <summary>
    /// Claude Desktop needs nothing connected, only English (<see cref="ClaudeLanguage"/>).
    /// Said here whatever it is set to, and as a problem when it is set to another language.
    /// </summary>
    private (string, bool) DesktopRow() =>
        _last?.ClaudeLocale is { } locale && !ClaudeLanguage.IsEnglish(locale)
            ? (WindowText.DesktopSetup(ClaudeLanguage.Name(locale)), false)
            : (WindowText.DesktopSetup(null), true);

    /// <summary>Shows the controls of the step, with its choices as they are saved now.</summary>
    private void ShowStep()
    {
        var s = _step;
        _code.Visible = _desktop.Visible = _browser.Visible = s == SetupStep.Where;
        _whenDone.Visible = _asArrives.Visible = s == SetupStep.When;
        _turnDown.Visible = _pause.Visible = s == SetupStep.What;
        _codeRow.Visible = s == SetupStep.Connect && _uses.Code;
        _desktopRow.Visible = s == SetupStep.Connect && _uses.Desktop;
        _browserRow.Visible = s == SetupStep.Connect && _uses.Browser;
        _autostartRow.Visible = s == SetupStep.Connect;

        var at = CurrentDuckAt;
        _whenDone.Checked = at == DuckAt.WhenDone;
        _asArrives.Checked = at == DuckAt.AsItArrives;
        var mode = Prefs.ReadMode();
        _turnDown.Checked = mode == MusicMode.TurnDown;
        _pause.Checked = mode == MusicMode.Pause;

        _next.Text = s switch
        {
            SetupStep.Welcome => "Set up Viblyy",
            SetupStep.Try => _tried ? "Done" : "Finish",
            _ => "Next",
        };
        _next.Kind = s == SetupStep.Try && !_tried ? ButtonKind.Standard : ButtonKind.Primary;
        _next.Enabled = s != SetupStep.Where || _uses.Any;
        _back.Visible = s != SetupStep.Welcome;
        _skip.Visible = s != SetupStep.Try;
        _skip.Text = s == SetupStep.Welcome ? "Skip" : "Skip setup";

        AccessibleName = Title();
        _relayout();
        PerformLayout();
        Invalidate();
    }

    private string Title() => _step switch
    {
        SetupStep.Welcome => $"{WindowText.WelcomeHeading1} {WindowText.WelcomeHeading2}",
        SetupStep.Where => WindowText.WhereTitle,
        SetupStep.When => WindowText.WhenTitle,
        SetupStep.What => WindowText.WhatTitle,
        SetupStep.Connect => WindowText.ConnectTitle,
        _ => _tried ? WindowText.DoneTitle : WindowText.TryTitle,
    };

    private string Body() => _step switch
    {
        SetupStep.Welcome => WindowText.WelcomeBody,
        SetupStep.Where => WindowText.WhereBody,
        SetupStep.When => WindowText.WhenBody(_uses),
        SetupStep.What => WindowText.WhatBody,
        SetupStep.Connect => WindowText.ConnectBody,
        _ => _tried ? WindowText.DoneBody : WindowText.TryBody(CurrentDuckAt, Prefs.ReadMode()),
    };

    /// <summary>The rows of the Connect step: what was picked, and Start with Windows for everyone.</summary>
    private IEnumerable<SettingRow> ConnectRows()
    {
        if (_uses.Code) yield return _codeRow;
        if (_uses.Desktop) yield return _desktopRow;
        if (_uses.Browser) yield return _browserRow;
        yield return _autostartRow;
    }

    private bool ShowSlowHint => _step == SetupStep.Try && !_tried && _last is not null && _last.Now - _tryFrom > Slow;

    public int HeightFor(int width) => Arrange(width, apply: false);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange(Width, apply: true);
        Tint();
    }

    /// <summary>
    /// Places the step's controls and texts and says how tall the card is. The same code
    /// measures and lays out, so the height the page reserves is the height the card uses.
    /// </summary>
    private int Arrange(int width, bool apply)
    {
        var S = L.S;
        var pad = S(32);
        var inner = width - pad * 2;
        var y = pad;

        if (_step == SetupStep.Welcome)
        {
            // The heading and its sentence on the left, the curve on the right, as the welcome always was.
            var pictureW = Math.Min(S(340), inner / 2);
            var textW = inner - pictureW - S(48);
            var body = Rich.Measure([new Run(Body(), L.T.Body, L.P.Text2)], textW).Height;
            var textH = L.T.Title.Height * 2 + S(8) + body;
            var buttonsY = y + textH + S(24);
            if (apply)
            {
                _textTop = y;
                _textWidth = textW;
                _picture = new Rectangle(pad + inner - pictureW, y + (textH + S(24) + S(32) - S(108)) / 2, pictureW, S(108));
                PlaceButtons(pad, inner, buttonsY, left: true);
            }
            return buttonsY + S(32) + pad;
        }

        // "Step 2 of 4", the question, and a sentence under it.
        var bodyH = Rich.Measure([new Run(Body(), L.T.Body, L.P.Text2)], inner).Height;
        if (apply)
        {
            _textTop = y;
            _textWidth = inner;
        }
        y += L.T.Caption.Height + S(4) + L.T.Title.Height + S(4) + bodyH + S(24);
        if (apply) _contentTop = y;

        switch (_step)
        {
            case SetupStep.Where:
                y = Tiles(y, pad, inner, apply, _code, _desktop, _browser);
                break;
            case SetupStep.When:
                y = Tiles(y, pad, inner, apply, _whenDone, _asArrives);
                break;
            case SetupStep.What:
                y = Tiles(y, pad, inner, apply, _turnDown, _pause);
                break;
            case SetupStep.Connect:
                foreach (var row in ConnectRows())
                {
                    if (apply) row.Bounds = new Rectangle(pad, y, inner, S(64));
                    y += S(64) + S(4);
                }
                y -= S(4);
                break;
            case SetupStep.Try:
                y += (S(32) + S(4)) * 2 - S(4);
                if (ShowSlowHint) y += S(16) + Rich.Measure([new Run(WindowText.TrySlow(_uses, _last?.HooksInstalled == true), L.T.Caption, L.P.Text2)], inner).Height;
                break;
        }

        y += S(32);
        if (apply) PlaceButtons(pad, inner, y, left: false);
        return y + S(32) + pad;
    }

    /// <summary>Side by side while each is at least 200 px wide, one under the other below that.</summary>
    private int Tiles(int y, int x, int width, bool apply, params ChoiceTile[] tiles)
    {
        var S = L.S;
        var gap = S(12);
        var across = (width - gap * (tiles.Length - 1)) / tiles.Length >= S(200);
        if (across)
        {
            var w = (width - gap * (tiles.Length - 1)) / tiles.Length;
            var h = tiles.Max(t => t.HeightFor(w));
            if (apply)
                for (var i = 0; i < tiles.Length; i++)
                    tiles[i].Bounds = new Rectangle(x + i * (w + gap), y, w, h);
            return y + h;
        }
        foreach (var t in tiles)
        {
            var h = t.HeightFor(width);
            if (apply) t.Bounds = new Rectangle(x, y, width, h);
            y += h + gap;
        }
        return y - gap;
    }

    // Skip on the left and Back and Next on the right, as in Windows' own setup; on the
    // welcome, the one button and Skip under the text.
    private void PlaceButtons(int x, int width, int y, bool left)
    {
        var S = L.S;
        var next = _next.Natural;
        var back = _back.Natural;
        var skip = _skip.Natural;
        if (left)
        {
            _next.Bounds = new Rectangle(x, y, next.Width, next.Height);
            _skip.Bounds = new Rectangle(_next.Right + S(8), y, skip.Width, skip.Height);
            return;
        }
        _next.Bounds = new Rectangle(x + width - next.Width, y, next.Width, next.Height);
        _back.Bounds = new Rectangle(_next.Left - S(8) - back.Width, y, back.Width, back.Height);
        _skip.Bounds = new Rectangle(x - S(12), y, skip.Width, skip.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var S = L.S;
        var x = S(32);
        var y = _textTop;

        if (_step == SetupStep.Welcome)
        {
            TextRenderer.DrawText(g, WindowText.WelcomeHeading1, L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
            y += L.T.Title.Height;
            TextRenderer.DrawText(g, WindowText.WelcomeHeading2, L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
            y += L.T.Title.Height + S(8);
            Rich.Draw(g, [new Run(Body(), L.T.Body, p.Text2)], _textWidth, new Point(x, y));
            DrawIntroCurve(g, _picture);
            return;
        }

        var step = WindowText.StepOf(Setup.Position(_step, _uses));
        TextRenderer.DrawText(g, step, L.T.CaptionStrong, new Point(x, y), p.BrandInk, TextFormatFlags.NoPadding);
        y += L.T.Caption.Height + S(4);
        TextRenderer.DrawText(g, Title(), L.T.Title, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Title.Height + S(4);
        Rich.Draw(g, [new Run(Body(), L.T.Body, p.Text2)], _textWidth, new Point(x, y));

        if (_step == SetupStep.Try) DrawChecklist(g, x, _contentTop);
    }

    // Two lines that tick themselves: Claude answering, then the music going down. Each is a
    // ring until it happens and a tick after, so the last step shows its own progress.
    private void DrawChecklist(Graphics g, int x, int y)
    {
        var p = L.P;
        var S = L.S;
        var mode = Prefs.ReadMode();
        var items = new[]
        {
            (_claudeSeen, _claudeSeen ? WindowText.TryClaudeSeen : WindowText.TryClaudeWaiting),
            (_tried, _tried ? WindowText.TryMusicDone(mode) : WindowText.TryMusicWaiting(mode)),
        };
        foreach (var (done, text) in items)
        {
            var mark = new Rectangle(x, y + S(6), S(20), S(20));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (done)
            {
                using var fill = new SolidBrush(p.Ok);
                g.FillEllipse(fill, mark);
                g.SmoothingMode = SmoothingMode.None;
                Shapes.Glyph(g, Glyph.Check, L.T.SmallIcons, p.IsDark ? p.Page : Color.White, mark);
            }
            else
            {
                using var ring = new Pen(p.Text3, S(1)) { DashPattern = [2f, 2f] };
                g.DrawEllipse(ring, mark.X, mark.Y, mark.Width - 1, mark.Height - 1);
                g.SmoothingMode = SmoothingMode.None;
            }
            TextRenderer.DrawText(g, text, done ? L.T.BodyStrong : L.T.Body, new Point(mark.Right + S(12), y + (S(32) - L.T.Body.Height) / 2),
                done ? p.Text : p.Text2, TextFormatFlags.NoPadding);
            y += S(32) + S(4);
        }
        if (ShowSlowHint)
            Rich.Draw(g, [new Run(WindowText.TrySlow(_uses, _last?.HooksInstalled == true), L.T.Caption, p.Text2)], _textWidth, new Point(x, y - S(4) + S(16)));
    }

    // Up, down when Claude answers, up again when you send: the whole product in one line.
    private void DrawIntroCurve(Graphics g, Rectangle r)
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

    // The answer being written is the shaded stretch; the music drops at its start or its end.
    private void DrawWhen(Graphics g, Rectangle r, bool on, bool early)
    {
        var p = L.P;
        float X(float f) => r.X + f * r.Width;
        float top = r.Y + L.S(8), low = r.Bottom - L.S(20);
        const float from = 0.22f, to = 0.72f;
        using (var band = new SolidBrush(Shapes.Mix(p.CurveFill, p.Line2, 0.5f)))
            g.FillRectangle(band, X(from), r.Y, X(to) - X(from), r.Height - L.S(14));
        var label = "answer";
        var lw = TextRenderer.MeasureText(label, L.T.Caption, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, label, L.T.Caption, new Point((int)((X(from) + X(to)) / 2 - lw / 2f), r.Bottom - L.T.Caption.Height), p.Text3, TextFormatFlags.NoPadding);

        var drop = early ? from : to;
        var points = new[]
        {
            new PointF(X(0), top), new PointF(X(drop), top), new PointF(X(drop) + L.S(6), low), new PointF(X(1), low),
        };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(on ? p.BrandInk : p.Text3, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points);
        g.SmoothingMode = SmoothingMode.None;
    }

    // Turned down is a lower line that goes on; paused is a line that stops, with the pause sign.
    private void DrawWhat(Graphics g, Rectangle r, bool on, bool pause)
    {
        var p = L.P;
        float X(float f) => r.X + f * r.Width;
        float top = r.Y + L.S(8), low = r.Y + r.Height * 0.62f, floor = r.Bottom - L.S(4);
        var ink = on ? p.BrandInk : p.Text3;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(ink, L.S(2)) { LineJoin = LineJoin.Round };
        if (pause)
        {
            g.DrawLines(pen, [new PointF(X(0), top), new PointF(X(0.4f), top), new PointF(X(0.4f) + L.S(6), floor), new PointF(X(0.55f), floor)]);
            g.SmoothingMode = SmoothingMode.None;
            // The pause sign where the music would have gone on, larger than the icon font's 16 px.
            using var big = new Font(L.T.Icons.FontFamily, L.S(24), GraphicsUnit.Pixel);
            var sign = L.S(32);
            Shapes.Glyph(g, Glyph.Pause, big, ink, new Rectangle((int)X(0.62f), (int)((top + floor) / 2 - sign / 2f), sign, sign));
            return;
        }
        g.DrawLines(pen, [new PointF(X(0), top), new PointF(X(0.4f), top), new PointF(X(0.4f) + L.S(6), low), new PointF(X(1), low)]);
        g.SmoothingMode = SmoothingMode.None;
    }
}
