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

    /// <summary>The least the glyph or the picture needs.</summary>
    private int LeastPicture => _picture is null ? L.S(32) : L.S(56);

    private int TextHeight(int width, bool roomy) => roomy
        ? L.T.Subtitle.Height + L.S(4) + Rich.Measure([new Run(_detail(), L.T.Body, L.P.Text2)], width - L.S(20) * 2).Height
        : L.T.BodyStrong.Height + L.S(2) + Rich.Measure([new Run(_detail(), L.T.Caption, L.P.Text2)], width - L.S(16) * 2).Height;

    /// <summary>The least height at this width. The setup makes its tiles as tall as the step has room for.</summary>
    public int HeightFor(int width) => L.S(16) + LeastPicture + L.S(12) + TextHeight(width, roomy: false) + L.S(16);

    /// <summary>
    /// Given a good deal more than its least height, a tile is drawn a size up: the name in
    /// the subtitle's type, a larger glyph, and the picture as large as its shape allows.
    /// At its least height everything in it would be lost in the room.
    /// </summary>
    private bool Roomy => Height >= HeightFor(Width) + L.S(64);

    /// <summary>How tall the name and its line are in the tile as it stands now.</summary>
    public int TextHeight() => TextHeight(Width, Roomy);

    /// <summary>
    /// The room kept for the text, when the tile beside it has a line more: set to the tallest
    /// of the row, so the names stand on one line across it. Zero is the tile's own.
    /// </summary>
    public int TextRoom { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var roomy = Roomy;
        var pad = L.S(roomy ? 20 : 16);
        var name = roomy ? L.T.Subtitle : L.T.BodyStrong;
        var detail = roomy ? L.T.Body : L.T.Caption;

        if (_checked)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var inset = L.S(1);
            using var path = Shapes.Rounded(new Rectangle(inset, inset, Width - inset * 2 - 1, Height - inset * 2 - 1), L.S(Radius));
            using var pen = new Pen(p.BrandInk, L.S(2));
            g.DrawPath(pen, path);
            g.SmoothingMode = SmoothingMode.None;
        }

        // The name and its line stand at the bottom, and what is above them is the picture's.
        var textW = Width - pad * 2;
        var pictureH = Math.Max(LeastPicture, Height - pad * 2 - L.S(12) - Math.Max(TextRoom, TextHeight(Width, roomy)));
        var mark = new Rectangle(Width - pad - L.S(20), pad, L.S(20), L.S(20));
        if (_picture is not null)
        {
            // No taller than its width bears: stretched to the room, a curve is a cliff.
            var w = mark.X - L.S(12) - pad;
            var h = Math.Min(pictureH, w * 9 / 20);
            _picture(g, new Rectangle(pad, pad + (pictureH - h) / 2, w, h), _checked);
        }
        else if (_glyph is not null)
        {
            var side = L.S(roomy ? 56 : 32);
            var tile = new Rectangle(pad, pad, side, side);
            Shapes.Fill(g, tile, L.S(roomy ? 8 : 4), p.ClaudeSoft);
            if (roomy)
            {
                using var big = new Font(L.T.Icons.FontFamily, L.S(28), GraphicsUnit.Pixel);
                Shapes.Glyph(g, _glyph, big, p.Claude, tile);
            }
            else Shapes.Glyph(g, _glyph, L.T.Icons, p.Claude, tile);
        }
        DrawMark(g, mark);

        var y = pad + pictureH + L.S(12);
        TextRenderer.DrawText(g, _title, name, new Rectangle(pad, y, textW, name.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        Rich.Draw(g, [new Run(_detail(), detail, p.Text2)], textW, new Point(pad, y + name.Height + L.S(roomy ? 4 : 2)));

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
    private int _textTop, _contentTop, _textWidth, _sideWidth;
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
        _ => _tried ? WindowText.DoneBody : WindowText.TryLead(CurrentDuckAt, Prefs.ReadMode()),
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

    /// <summary>
    /// The height of the tallest step, whichever is shown. The window was once fitted to the
    /// page when the setup opened, and that was on the welcome, the shortest: every step after
    /// it had to be scrolled (seen 2026-10-08). With one height Back and Next stay where they
    /// were from step to step, and the card fits the window's 630 at the width it is drawn
    /// for (StatusWindow.LayoutNow).
    /// </summary>
    public int HeightFor(int width) => Enum.GetValues<SetupStep>().Max(step => Tallest(step, width));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Place(Width, Height);
        Tint();
    }

    private int HeadHeight(int bodyHeight) => L.T.Caption.Height + L.S(4) + L.T.Title.Height + L.S(4) + bodyHeight;

    private int BodyHeight(string body, int width) => Rich.Measure([new Run(body, L.T.Body, L.P.Text2)], width).Height;

    /// <summary>The welcome's text beside its picture: how wide, and how tall with the heading's two lines.</summary>
    private (int Width, int Height) WelcomeText(int inner)
    {
        var width = inner - Math.Min(L.S(340), inner / 2) - L.S(48);
        return (width, L.T.Title.Height * 2 + L.S(8) + BodyHeight(WindowText.WelcomeBody, width));
    }

    /// <summary>
    /// What a step needs at its tallest, whatever was answered before it: every row of the
    /// Connect step, the longest sentence a step can open with, and the last step's hint.
    /// Measured from the same parts <see cref="Place"/> lays out.
    /// </summary>
    private int Tallest(SetupStep step, int width)
    {
        var S = L.S;
        var pad = S(32);
        var inner = width - pad * 2;
        if (step == SetupStep.Welcome) return pad + WelcomeText(inner).Height + S(24) + S(32) + pad;

        var content = step switch
        {
            SetupStep.Where => TilesHeight(inner, _code, _desktop, _browser),
            SetupStep.When => TilesHeight(inner, _whenDone, _asArrives),
            SetupStep.What => TilesHeight(inner, _turnDown, _pause),
            SetupStep.Connect => (S(64) + S(4)) * 4 - S(4),
            _ => Math.Max(ToDoHeight(inner - PanelWidth(inner) - S(48), SetupUses.Everything), S(160)) + S(16) + new[] { true, false }.Max(code =>
                Rich.Measure([new Run(WindowText.TrySlow(new SetupUses(code, true, true), false), L.T.Caption, L.P.Text2)], inner).Height),
        };
        var body = Bodies(step).Max(b => BodyHeight(b, inner));
        return pad + HeadHeight(body) + S(24) + content + S(32) + S(32) + pad;
    }

    /// <summary>Every sentence a step can have under its title.</summary>
    private static IEnumerable<string> Bodies(SetupStep step) => step switch
    {
        SetupStep.Where => [WindowText.WhereBody],
        SetupStep.When =>
            from code in new[] { true, false }
            from desktop in new[] { true, false }
            from browser in new[] { true, false }
            select WindowText.WhenBody(new SetupUses(code, desktop, browser)),
        SetupStep.What => [WindowText.WhatBody],
        SetupStep.Connect => [WindowText.ConnectBody],
        _ =>
        [
            WindowText.DoneBody,
            .. from at in Enum.GetValues<DuckAt>() from mode in Enum.GetValues<MusicMode>() select WindowText.TryLead(at, mode),
        ],
    };

    /// <summary>
    /// Places the step's controls and texts in the card's height. The title is at the top and
    /// the buttons at the bottom in every step; what is between them is the step's own.
    /// </summary>
    private void Place(int width, int height)
    {
        var S = L.S;
        var pad = S(32);
        var inner = width - pad * 2;

        if (_step == SetupStep.Welcome)
        {
            // The heading and its sentence on the left, the curve on the right, as the welcome
            // always was; in the middle of the card's height, which is a later step's.
            var (textW, textH) = WelcomeText(inner);
            var block = textH + S(24) + S(32);
            var top = Math.Max(pad, (height - block) / 2);
            var pictureW = Math.Min(S(340), inner / 2);
            var pictureH = Math.Min(S(140), block);
            _textTop = top;
            _textWidth = textW;
            _picture = new Rectangle(pad + inner - pictureW, top + (block - pictureH) / 2, pictureW, pictureH);
            PlaceButtons(pad, inner, top + textH + S(24), left: true);
            return;
        }

        // "Step 2 of 4", the question, and a sentence under it.
        _textTop = pad;
        _textWidth = inner;
        // The last step's sentence becomes a longer one when the music goes down: its room is
        // kept from the start, so the list and the panel stay where they are at that moment.
        var body = _step == SetupStep.Try ? Bodies(_step).Max(b => BodyHeight(b, inner)) : BodyHeight(Body(), inner);
        var y = pad + HeadHeight(body) + S(24);
        _contentTop = y;
        var buttons = height - pad - S(32);
        var room = buttons - S(32) - y;

        switch (_step)
        {
            case SetupStep.Where:
                PlaceTiles(y, pad, inner, room, _code, _desktop, _browser);
                break;
            case SetupStep.When:
                PlaceTiles(y, pad, inner, room, _whenDone, _asArrives);
                break;
            case SetupStep.What:
                PlaceTiles(y, pad, inner, room, _turnDown, _pause);
                break;
            case SetupStep.Connect:
                foreach (var row in ConnectRows())
                {
                    row.Bounds = new Rectangle(pad, y, inner, S(64));
                    y += S(64) + S(4);
                }
                break;
            case SetupStep.Try:
                // What to do on the left, what Viblyy has seen of it on the right, as tall as
                // the step has room for; the hint, once it is due, in a line under both.
                var hint = ShowSlowHint ? S(16) + Rich.Measure([new Run(SlowHint(), L.T.Caption, L.P.Text2)], inner).Height : 0;
                var panelW = PanelWidth(inner);
                _picture = new Rectangle(pad + inner - panelW, y, panelW, room - hint);
                _sideWidth = inner - panelW - S(48);
                break;
        }
        PlaceButtons(pad, inner, buttons, left: false);
    }

    /// <summary>The last step's panel, as wide as the welcome's curve: the two are the same picture.</summary>
    private int PanelWidth(int inner) => Math.Min(L.S(340), inner / 2);

    private string SlowHint() => WindowText.TrySlow(_uses, _last?.HooksInstalled == true);

    /// <summary>The two things to do in the last step, and where the second is done.</summary>
    private static (string Name, string Detail)[] ToDo(SetupUses uses, string? playing) =>
    [
        (WindowText.TryPlay, WindowText.TryPlayDetail(playing)),
        (WindowText.TrySend, WindowText.TrySendDetail(uses)),
    ];

    // A size up from a row of Settings, like the tiles of the steps before: this list is the
    // one thing to read here.
    private int ToDoRow(string detail, int width) => Math.Max(L.S(32),
        L.T.Subtitle.Height + L.S(2) + Rich.Measure([new Run(detail, L.T.Body, L.P.Text2)], width - L.S(32) - L.S(16)).Height);

    private int ToDoHeight(int width, SetupUses uses) =>
        ToDo(uses, null).Sum(item => ToDoRow(item.Detail, width) + L.S(24)) - L.S(24);

    /// <summary>Side by side while each is at least 200 px wide, one under the other below that.</summary>
    private bool Across(int width, int count) => (width - L.S(12) * (count - 1)) / count >= L.S(200);

    private int TilesHeight(int width, params ChoiceTile[] tiles)
    {
        var gap = L.S(12);
        return Across(width, tiles.Length)
            ? tiles.Max(t => t.HeightFor((width - gap * (tiles.Length - 1)) / tiles.Length))
            : tiles.Sum(t => t.HeightFor(width) + gap) - gap;
    }

    /// <summary>Side by side the tiles take all the room the step has; stacked, each its own height.</summary>
    private void PlaceTiles(int y, int x, int width, int room, params ChoiceTile[] tiles)
    {
        var gap = L.S(12);
        if (Across(width, tiles.Length))
        {
            var w = (width - gap * (tiles.Length - 1)) / tiles.Length;
            var h = Math.Max(room, tiles.Max(t => t.HeightFor(w)));
            for (var i = 0; i < tiles.Length; i++)
                tiles[i].Bounds = new Rectangle(x + i * (w + gap), y, w, h);
            var text = tiles.Max(t => t.TextHeight());
            foreach (var t in tiles) t.TextRoom = text;
            return;
        }
        foreach (var t in tiles)
        {
            var h = t.HeightFor(width);
            t.Bounds = new Rectangle(x, y, width, h);
            t.TextRoom = 0;
            y += h + gap;
        }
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

        if (_step == SetupStep.Try) DrawTry(g, x, _contentTop);
    }

    // The last step, in two halves that cannot be taken for each other. On the left what the
    // person does, as a numbered list: 1 and 2, not rings, which read as boxes to tick
    // (2026-10-08). On the right what Viblyy has seen of it: one line of status over the
    // welcome's curve, lit as far as things have come. A number becomes a tick once Viblyy
    // knows it was done: the music as soon as it plays, by its name, and before any message
    // (2026-10-08: it stayed a number until the answer, and read as if nothing had heard the
    // music); the message when Claude is seen. The music's tick is the moment's, and goes
    // again if the music stops before the answer: then there is nothing to turn down.
    private void DrawTry(Graphics g, int x, int y)
    {
        var p = L.P;
        var S = L.S;
        var playing = _last?.Playing;
        var done = new[] { _tried || playing is not null, _claudeSeen || _tried };
        var items = ToDo(_uses, _tried ? null : playing);
        var textX = x + S(32) + S(16);
        var textW = _sideWidth - S(32) - S(16);
        for (var i = 0; i < items.Length; i++)
        {
            var (name, detail) = items[i];
            var disc = new Rectangle(x, y, S(32), S(32));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(done[i] ? p.Ok : Shapes.Mix(p.Card, p.BrandInk, p.IsDark ? 0.22f : 0.12f)))
                g.FillEllipse(fill, disc);
            g.SmoothingMode = SmoothingMode.None;
            if (done[i]) Shapes.Glyph(g, Glyph.Check, L.T.SmallIcons, p.IsDark ? p.Page : Color.White, disc);
            else
                TextRenderer.DrawText(g, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), L.T.BodyStrong, disc, p.IsDark ? p.Text : p.BrandInk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, name, L.T.Subtitle, new Point(textX, y + (S(32) - L.T.Subtitle.Height) / 2), p.Text, TextFormatFlags.NoPadding);
            Rich.Draw(g, [new Run(detail, L.T.Body, p.Text2)], textW, new Point(textX, y + (S(32) - L.T.Subtitle.Height) / 2 + L.T.Subtitle.Height + S(2)));
            y += ToDoRow(detail, _sideWidth) + S(24);
        }

        // The panel: a darker inset, so it reads as something shown, not something to press.
        var panel = _picture;
        Shapes.Fill(g, panel, S(8), p.Page, p.Line);
        var pad = S(16);
        var mode = Prefs.ReadMode();
        // The line names what is still missing: the music first, then the message.
        var (text, ink) = _tried ? (WindowText.TryMusicDone(mode), p.Text)
            : _claudeSeen ? (WindowText.TryClaudeSeen, p.Text)
            : playing is null ? (WindowText.TryMusicMissing, p.Text2)
            : (WindowText.TryClaudeWaiting, p.Text2);
        var mark = new Rectangle(panel.X + pad, panel.Y + pad, S(20), S(20));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_tried)
        {
            using var fill = new SolidBrush(p.Ok);
            g.FillEllipse(fill, mark);
            g.SmoothingMode = SmoothingMode.None;
            Shapes.Glyph(g, Glyph.Check, L.T.SmallIcons, p.IsDark ? p.Page : Color.White, mark);
        }
        else
        {
            // A dot that beats once a second, with the app's own tick: Viblyy is listening.
            var beat = _last is { } state && state.Now.Second % 2 == 0;
            var d = S(beat ? 10 : 8);
            using var dot = new SolidBrush(_claudeSeen ? p.BrandInk : beat ? p.Text2 : p.Text3);
            g.FillEllipse(dot, mark.X + (mark.Width - d) / 2f, mark.Y + (mark.Height - d) / 2f, d, d);
            g.SmoothingMode = SmoothingMode.None;
        }
        TextRenderer.DrawText(g, text, _tried || _claudeSeen ? L.T.BodyStrong : L.T.Body,
            new Rectangle(mark.Right + S(8), mark.Y, panel.Right - pad - mark.Right - S(8), mark.Height), ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        var top = mark.Bottom + S(12);
        var curve = new Rectangle(panel.X + pad, top, panel.Width - pad * 2, panel.Bottom - pad - top);
        var shape = Math.Min(curve.Height, curve.Width * 9 / 20);
        DrawIntroCurve(g, new Rectangle(curve.X, curve.Y + (curve.Height - shape) / 2, curve.Width, shape),
            lit: _tried ? 4 : playing is not null ? 2 : 0, answered: _claudeSeen || _tried, sent: false);

        if (ShowSlowHint)
            Rich.Draw(g, [new Run(SlowHint(), L.T.Caption, p.Text2)], _textWidth, new Point(x, panel.Bottom + S(16)));
    }

    // Up, down when Claude answers, up again when you send: the whole product in one line.
    // In the last step it is lit only as far as things have come: of its six points, the
    // two before the drop while music plays and the four through the quiet once it went down
    // (lit), and the dot where Claude answers once Claude does. The welcome draws it whole.
    private void DrawIntroCurve(Graphics g, Rectangle r, int lit = 6, bool answered = true, bool sent = true)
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
        using (var pen = new Pen(lit == points.Length ? p.BrandInk : p.Line2, L.S(2)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, points);
        if (lit is > 1 and < 6)
        {
            // A pixel thicker than the unlit: at two it was hard to tell from it.
            using var bright = new Pen(p.BrandInk, L.S(3)) { LineJoin = LineJoin.Round };
            g.DrawLines(bright, points[..lit]);
        }
        using (var dot = new SolidBrush(p.Text))
        using (var unlit = new SolidBrush(p.Text3))
        {
            var d = L.S(8);
            g.FillEllipse(answered ? dot : unlit, X(0.3225f) - d / 2f, (top + low) / 2 - d / 2f, d, d);
            g.FillEllipse(sent ? dot : unlit, X(0.6625f) - d / 2f, (top + low) / 2 - d / 2f, d, d);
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
            // The pause sign where the music would have gone on, larger than the icon font's 16 px
            // and growing with the picture.
            var size = Math.Max(L.S(24), r.Height * 3 / 10);
            using var big = new Font(L.T.Icons.FontFamily, size, GraphicsUnit.Pixel);
            var sign = size * 4 / 3;
            Shapes.Glyph(g, Glyph.Pause, big, ink, new Rectangle((int)X(0.62f), (int)((top + floor) / 2 - sign / 2f), sign, sign));
            return;
        }
        g.DrawLines(pen, [new PointF(X(0), top), new PointF(X(0.4f), top), new PointF(X(0.4f) + L.S(6), low), new PointF(X(1), low)]);
        g.SmoothingMode = SmoothingMode.None;
    }
}
