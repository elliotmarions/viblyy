using System.Drawing.Drawing2D;

namespace Viblyy.Ui;

/// <summary>
/// One answer among a few, drawn as a tile: Windows 11's selection card. A glyph, a name, a
/// line under it, and a tick in the corner once chosen. Several can be on (<see cref="Multi"/>,
/// a check box to a screen reader) or one of them (a radio button).
///
/// In the type and the measures of a tile of Settings (<see cref="SettingTile"/>), since
/// 2026-10-11: the setup is laid out as Settings is, and its tiles are that page's tiles
/// with a tick. Without a glyph the tile is a row: the name and its line, and the tick.
/// </summary>
internal sealed class ChoiceTile : Surface
{
    private readonly string? _glyph;
    private readonly string _title;
    private readonly Func<string> _detail;
    private bool _checked, _hover;

    public ChoiceTile(Look look, string title, Func<string> detail, string? glyph = null, bool multi = false) : base(look)
    {
        _title = title;
        _detail = detail;
        _glyph = glyph;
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

    private IReadOnlyList<Run> DetailRuns() => [new Run(_detail(), L.T.Caption, L.P.Text3)];

    /// <summary>How wide the line under the name may run: beside the tick in a row, under it in a tile.</summary>
    private int TextWidth(int width) => Math.Max(L.S(80), width - L.S(32) - (_glyph is null ? L.S(20 + 12) : 0));

    /// <summary>The least height at this width: everything it shows, with the line wrapped.</summary>
    public int Least(int width) =>
        L.S(16) + (_glyph is null ? 0 : L.S(32 + 8)) + L.T.BodyStrong.Height + L.S(4) + Rich.Measure(DetailRuns(), TextWidth(width)).Height + L.S(16);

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

        var textW = TextWidth(Width);
        var runs = DetailRuns();
        int y;
        if (_glyph is null)
        {
            // A row: the name and its line in the middle of its height, the tick at the right.
            var text = L.T.BodyStrong.Height + L.S(4) + Rich.Measure(runs, textW).Height;
            y = (Height - text) / 2;
            DrawMark(g, new Rectangle(Width - pad - L.S(20), (Height - L.S(20)) / 2, L.S(20), L.S(20)));
        }
        else
        {
            var tile = new Rectangle(pad, pad, L.S(32), L.S(32));
            Shapes.Fill(g, tile, L.S(4), p.ClaudeSoft);
            Shapes.Glyph(g, _glyph, L.T.Icons, p.Claude, tile);
            DrawMark(g, new Rectangle(Width - pad - L.S(20), pad + L.S(6), L.S(20), L.S(20)));
            y = pad + L.S(32 + 8);
        }
        TextRenderer.DrawText(g, _title, L.T.BodyStrong, new Rectangle(pad, y, textW, L.T.BodyStrong.Height), p.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        Rich.Draw(g, runs, textW, new Point(pad, y + L.T.BodyStrong.Height + L.S(4)));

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
/// One step of the setup, named in the column on the left the way Settings names its pages
/// (<see cref="RailItem"/>): its number, its name, and under it what was answered, once it
/// has been open. The step that is open carries the pill; a step that has been open carries
/// a tick and can be gone back to; a step still ahead is only named.
/// </summary>
internal sealed class StepItem : Painted
{
    private readonly string _title;
    private readonly Func<(string Text, bool Ok)?> _summary;
    private bool _hover, _open, _seen;
    private int _number;

    public StepItem(Look look, string title, Func<(string Text, bool Ok)?> summary) : base(look)
    {
        _title = title;
        _summary = summary;
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        AccessibleRole = AccessibleRole.PageTab;
        AccessibleName = title;
    }

    /// <summary>Where the step stands among those shown, whether it is the open one, and whether it has been open.</summary>
    public void Show(int number, bool open, bool seen)
    {
        _number = number;
        _open = open;
        _seen = seen;
        TabStop = CanGo;
        Cursor = CanGo ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    /// <summary>A step that has been open, and is not the one open now, can be gone to.</summary>
    public bool CanGo => _seen && !_open;

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        if (_open || (_hover && CanGo)) Shapes.Fill(g, ClientRectangle, L.S(4), _open ? p.Card : p.CardHover);
        if (_open)
        {
            var pill = new Rectangle(0, Height / 2 - L.S(8), L.S(3), L.S(16));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Shapes.Rounded(pill, L.S(1)))
            using (var brush = new SolidBrush(p.BrandInk))
                g.FillPath(brush, path);
            g.SmoothingMode = SmoothingMode.None;
        }

        // The number in a ring, where a page of Settings has its icon; a tick once the step has been open.
        var disc = new Rectangle(L.S(8 + 6), (Height - L.S(20)) / 2, L.S(20), L.S(20));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (CanGo)
        {
            using (var fill = new SolidBrush(p.IsDark ? p.BrandInk : p.Brand))
                g.FillEllipse(fill, disc);
            g.SmoothingMode = SmoothingMode.None;
            Shapes.Glyph(g, Glyph.Check, L.S(12), p.IsDark ? p.Page : p.OnBrand, disc);
        }
        else
        {
            using (var ring = new Pen(_open ? p.BrandInk : p.Line2, L.S(1)))
                g.DrawEllipse(ring, disc.X, disc.Y, disc.Width - 1, disc.Height - 1);
            g.SmoothingMode = SmoothingMode.None;
            TextRenderer.DrawText(g, _number.ToString(System.Globalization.CultureInfo.InvariantCulture), L.T.CaptionStrong, disc, _open ? p.Text : p.Text3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        var x = L.S(8 + 32 + 8);
        var w = Math.Max(0, Width - x - L.S(8));
        var said = _summary();
        AccessibleDescription = said?.Text ?? "";
        const TextFormatFlags oneLine = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        var top = (Height - L.T.BodyStrong.Height - (said is null ? 0 : L.T.Caption.Height)) / 2;
        TextRenderer.DrawText(g, _title, L.T.BodyStrong, new Rectangle(x, top, w, L.T.BodyStrong.Height), _open || _seen ? p.Text : p.Text2, oneLine);
        if (said is { } line)
            TextRenderer.DrawText(g, line.Text, L.T.Caption, new Rectangle(x, top + L.T.BodyStrong.Height, w, L.T.Caption.Height), line.Ok ? p.Ok : p.Text3, oneLine);

        if (Focused && ShowFocusCues)
            using (var pen = new Pen(p.Text, L.S(2)))
                g.DrawRectangle(pen, Rectangle.Inflate(ClientRectangle, -L.S(2), -L.S(2)));
    }

    protected override void OnClick(EventArgs e)
    {
        if (CanGo) base.OnClick(e);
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
/// The first start, in the window: the welcome, where Claude is used, when and how the music
/// goes down, connecting what needs it, and the music really going down once. The steps and
/// which of them are shown are <see cref="Setup"/>'s; this draws them.
///
/// Every choice is saved the moment it is made, so a setup left halfway still counts, and the
/// last step is proved by the music itself rather than by a tour of Settings.
///
/// Since 2026-10-11 it is laid out across the window, as the pages it stands in for are, and
/// no longer a card 776 wide in the window's middle (docs/desktop.md, "The setup is laid out
/// across"). The welcome is Now's two columns (<see cref="Cover"/>): the words on the left,
/// viblyy.com's demo running on the right. Every step after it is Settings: the steps named
/// down the left, each with what was answered under it, Skip at that column's foot, and the
/// open step on the right — the question, its tiles, and Back and Next at the bottom, where
/// they stay from step to step, since the page is as tall as the window whatever it shows.
/// "When" and "What" are drawn by the picture over Settings' Music page
/// (<see cref="HowView"/>), which moves as a tile is chosen: the same line the person meets
/// again in Settings. It is a page and not a card: its fill is the page's, and it has no line.
/// </summary>
internal sealed class SetupCard : Surface
{
    private readonly WindowActions _do;
    private readonly Action<SetupUses?> _finish;

    private SetupStep _step = SetupStep.Welcome;
    private SetupStep _furthest = SetupStep.Welcome;
    private SetupUses _uses = SetupUses.None;
    private DateTimeOffset _tryFrom;
    private bool _claudeSeen, _tried;
    private WindowState? _last;
    // What was chosen here, until the app's state says the same a second later.
    private DuckAt? _duckAt;

    private readonly DemoStage _demo;
    private readonly FluentButton _next, _back, _skip;
    private readonly Dictionary<SetupStep, StepItem> _items = [];
    private readonly TextBlock _footer;
    private readonly ChoiceTile _code, _desktop, _browser;
    private readonly ChoiceTile _whenDone, _asArrives;
    private readonly ChoiceTile _turnDown, _pause;
    private readonly HowView _how;
    private readonly FluentButton _connect, _getExtension;
    private readonly ToggleSwitch _autostartSwitch;
    private readonly SettingTile _codeTile, _desktopTile, _browserTile, _autostartTile;

    // Where OnLayout put what OnPaint draws: the welcome's card and its words, a step's
    // title and sentence, and the last step's picture and its two tiles.
    private Rectangle _card, _picture;
    private readonly Rectangle[] _toDo = new Rectangle[2];
    private int _textLeft, _textTop, _textWidth, _hintTop;

    /// <summary>How long the last step waits before it says what usually stands in the way.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(45);

    /// <summary>The column of steps, and what is between it and the open step: Settings' own measures.</summary>
    private const int Rail = 200, RailGap = 24;

    public SetupCard(Look look, WindowActions actions, Action<SetupUses?> finish) : base(look)
    {
        _do = actions;
        _finish = finish;
        AccessibleRole = AccessibleRole.Grouping;

        _demo = new DemoStage(look);

        foreach (var step in Enum.GetValues<SetupStep>().Where(s => s != SetupStep.Welcome))
        {
            var item = new StepItem(look, WindowText.SetupStepName(step), () => step <= _furthest ? Summary(step) : null);
            item.Click += (_, _) => { if (_uses.Any) Go(step); };
            _items[step] = item;
        }

        _code = new ChoiceTile(look, WindowText.ClaudeCode, () => WindowText.WhereCode, Glyph.Terminal, multi: true);
        _desktop = new ChoiceTile(look, WindowText.ClaudeDesktop, () => WindowText.WhereDesktop, Glyph.Chat, multi: true);
        _browser = new ChoiceTile(look, WindowText.ClaudeInChrome, () => WindowText.WhereBrowser, Glyph.Globe, multi: true);
        foreach (var tile in new[] { _code, _desktop, _browser })
            tile.Chosen += (_, _) =>
            {
                _uses = new SetupUses(_code.Checked, _desktop.Checked, _browser.Checked);
                ShowStep();
            };

        _how = new HowView(look);
        _whenDone = new ChoiceTile(look, WindowText.WhenDone, () => WindowText.WhenDoneDetail);
        _asArrives = new ChoiceTile(look, WindowText.WhenArrives, () => WindowText.WhenArrivesDetail);
        _whenDone.Chosen += (_, _) => ChooseWhen(DuckAt.WhenDone);
        _asArrives.Chosen += (_, _) => ChooseWhen(DuckAt.AsItArrives);

        _turnDown = new ChoiceTile(look, WindowText.WhatDown, () => WindowText.WhatDownDetail(Prefs.ReadDuckLevel()));
        _pause = new ChoiceTile(look, WindowText.WhatPause, () => WindowText.WhatPauseDetail);
        _turnDown.Chosen += (_, _) => ChooseWhat(MusicMode.TurnDown);
        _pause.Chosen += (_, _) => ChooseWhat(MusicMode.Pause);

        // The Connect step, in the tiles of Settings' Connections page: what was picked, each
        // with its state in the corner, and Start with Windows for everyone.
        _connect = new FluentButton(look, "Connect", ButtonKind.Primary);
        _connect.Click += (_, _) => { if (_last?.HooksInstalled != true) _do.ConnectHooks(); };
        _codeTile = new SettingTile(look, Glyph.Terminal, WindowText.ClaudeCode,
            () => _last is null ? (WindowText.ConnectHint, false) : (WindowText.HooksSignal(_last.HooksInstalled, _last.LastHookSignal, _last.Now), false),
            _connect, () => (WindowText.Connected(_last?.HooksInstalled == true), _last?.HooksInstalled == true), claude: true);
        // Claude Desktop needs nothing connected, only English (ClaudeLanguage). Said here
        // whatever it is set to, and without "Following" when it is set to another language.
        _desktopTile = new SettingTile(look, Glyph.Chat, WindowText.ClaudeDesktop,
            () => (WindowText.DesktopSetup(OtherLanguage), false), null,
            () => OtherLanguage is null ? (WindowText.DesktopFollowed, true) : null, claude: true);
        // Not linked may be an extension not installed: the button is the way to it.
        _getExtension = new FluentButton(look, WindowText.GetExtension);
        _getExtension.Click += (_, _) => _do.OpenExtension();
        _browserTile = new SettingTile(look, Glyph.Globe, WindowText.BrowserMusic,
            () => (WindowText.BrowserHint(_last?.BrowserLinked == true, _last?.BrowserOff == true), false), _getExtension,
            () => (WindowText.BrowserStatus(_last?.BrowserLinked == true, _last?.BrowserOff == true), _last?.BrowserLinked == true), claude: true);
        _autostartSwitch = new ToggleSwitch(look, "Start with Windows");
        _autostartSwitch.Toggled += (_, _) => _do.SetAutostart(_autostartSwitch.Checked);
        _autostartTile = new SettingTile(look, Glyph.Power, "Start with Windows", () => (WindowText.AutostartHint, false), _autostartSwitch);

        _back = new FluentButton(look, "Back");
        _back.Click += (_, _) => Go(Setup.Previous(_step, _uses));
        _next = new FluentButton(look, "", ButtonKind.Primary);
        _next.Click += (_, _) => Forward();
        _skip = new FluentButton(look, "Skip setup");
        _skip.Click += (_, _) => _finish(_step == SetupStep.Welcome ? null : _uses);
        _footer = new TextBlock(look, () => [new Run(WindowText.SetupFoot, L.T.Caption, L.P.Text3)]);

        // In the order they are read, which is the order Tab goes through them.
        Controls.AddRange([.. _items.Values, _code, _desktop, _browser, _how, _whenDone, _asArrives, _turnDown, _pause,
            _codeTile, _desktopTile, _browserTile, _autostartTile, _back, _next, _skip, _footer, _demo]);
        ShowStep();
    }

    public override Color Fill => L.P.Page;

    public override Color? Border => null;

    public SetupStep Step => _step;

    /// <summary>For the screenshots: a step as it looks with these answers.</summary>
    public void Show(SetupStep step, SetupUses uses, bool claudeSeen = false, bool tried = false)
    {
        _uses = uses;
        _step = step;
        if (step > _furthest) _furthest = step;
        _claudeSeen = claudeSeen;
        _tried = tried;
        _tryFrom = DateTimeOffset.Now;
        _code.Checked = uses.Code;
        _desktop.Checked = uses.Desktop;
        _browser.Checked = uses.Browser;
        ShowStep();
    }

    /// <summary>The app's latest state, once a second while the window is open.</summary>
    public void Refresh(WindowState state)
    {
        _last = state;
        if (_duckAt == state.View.DuckAt) _duckAt = null;
        _autostartSwitch.Checked = state.AutostartOn;
        _connect.Visible = !state.HooksInstalled;
        _getExtension.Visible = !state.BrowserLinked && !state.BrowserOff;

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
        // The last step's hint comes after a while, and takes its room from the picture.
        if (_step == SetupStep.Try) PerformLayout();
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
        if (step > _furthest) _furthest = step;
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
        _duckAt = at;
        _whenDone.Checked = at == DuckAt.WhenDone;
        _asArrives.Checked = at == DuckAt.AsItArrives;
        _do.SetDuckAt(at);
        Drawn();
    }

    private void ChooseWhat(MusicMode mode)
    {
        _turnDown.Checked = mode == MusicMode.TurnDown;
        _pause.Checked = mode == MusicMode.Pause;
        _do.SetMode(mode);
        Drawn();
    }

    /// <summary>The line is drawn again for what is chosen now, and the column says it.</summary>
    private void Drawn()
    {
        _how.Show(Prefs.ReadMode(), CurrentDuckAt, Prefs.ReadDuckLevel());
        foreach (var item in _items.Values) item.Invalidate();
    }

    private DuckAt CurrentDuckAt => _duckAt ?? _last?.View.DuckAt ?? Prefs.ReadDuckAt();

    /// <summary>The language Claude Desktop is set to, when it is not English; null when it is, or has never run.</summary>
    private string? OtherLanguage =>
        _last?.ClaudeLocale is { } locale && !ClaudeLanguage.IsEnglish(locale) ? ClaudeLanguage.Name(locale) : null;

    /// <summary>What a step was answered with, for the line under its name.</summary>
    private (string Text, bool Ok) Summary(SetupStep step)
    {
        switch (step)
        {
            case SetupStep.Where:
                return (WindowText.WhereSummary(_uses), false);
            case SetupStep.When:
                return (CurrentDuckAt == DuckAt.AsItArrives ? WindowText.WhenArrives : WindowText.WhenDone, false);
            case SetupStep.What:
                return (WindowText.WhatSummary(Prefs.ReadMode(), Prefs.ReadDuckLevel()), false);
            case SetupStep.Connect:
                var missing = (_uses.Code && _last?.HooksInstalled != true ? 1 : 0) + (_uses.Browser && _last?.BrowserLinked != true ? 1 : 0);
                return (WindowText.ConnectionsSummary(missing), missing == 0);
            default:
                return (WindowText.TrySummary(_tried), _tried);
        }
    }

    /// <summary>The steps this person walks through, without the welcome, which is not one of the column's.</summary>
    private List<SetupStep> Steps() => Setup.Steps(_uses).Where(s => s != SetupStep.Welcome).ToList();

    /// <summary>The tiles of the Connect step: what was picked, and Start with Windows for everyone.</summary>
    private List<SettingTile> ConnectTiles()
    {
        var tiles = new List<SettingTile>();
        if (_uses.Code) tiles.Add(_codeTile);
        if (_uses.Desktop) tiles.Add(_desktopTile);
        if (_uses.Browser) tiles.Add(_browserTile);
        tiles.Add(_autostartTile);
        return tiles;
    }

    /// <summary>Shows the controls of the step, with its choices as they are saved now.</summary>
    private void ShowStep()
    {
        var s = _step;
        var welcome = s == SetupStep.Welcome;
        _demo.Visible = welcome;
        _code.Visible = _desktop.Visible = _browser.Visible = s == SetupStep.Where;
        _whenDone.Visible = _asArrives.Visible = s == SetupStep.When;
        _turnDown.Visible = _pause.Visible = s == SetupStep.What;
        _how.Visible = s is SetupStep.When or SetupStep.What;
        var connect = s == SetupStep.Connect ? ConnectTiles() : [];
        foreach (var tile in new[] { _codeTile, _desktopTile, _browserTile, _autostartTile }) tile.Visible = connect.Contains(tile);

        var steps = Steps();
        foreach (var (step, item) in _items)
        {
            var at = steps.IndexOf(step);
            item.Visible = !welcome && at >= 0;
            if (at >= 0) item.Show(at + 1, step == s, step <= _furthest);
        }
        _footer.Visible = !welcome;

        var duckAt = CurrentDuckAt;
        _whenDone.Checked = duckAt == DuckAt.WhenDone;
        _asArrives.Checked = duckAt == DuckAt.AsItArrives;
        var mode = Prefs.ReadMode();
        _turnDown.Checked = mode == MusicMode.TurnDown;
        _pause.Checked = mode == MusicMode.Pause;
        if (_how.Visible) _how.Show(mode, duckAt, Prefs.ReadDuckLevel());

        _next.Text = s switch
        {
            SetupStep.Welcome => "Set up Viblyy",
            SetupStep.Try => _tried ? "Done" : "Finish",
            _ => "Next",
        };
        _next.Kind = welcome ? ButtonKind.Cover : s == SetupStep.Try && !_tried ? ButtonKind.Standard : ButtonKind.Primary;
        _next.Enabled = s != SetupStep.Where || _uses.Any;
        _back.Visible = !welcome;
        _skip.Visible = s != SetupStep.Try;
        _skip.Text = welcome ? "Skip" : "Skip setup";
        // Beside the welcome's button it is a word; at the column's foot it is a button, as Quit is in Settings.
        _skip.Kind = welcome ? ButtonKind.Subtle : ButtonKind.Standard;

        AccessibleName = Title();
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

    private static readonly string[] WelcomeLines = [WindowText.WelcomeHeading1, WindowText.WelcomeHeading2];

    private bool ShowSlowHint => _step == SetupStep.Try && !_tried && _last is not null && _last.Now - _tryFrom > Slow;

    private string SlowHint() => WindowText.TrySlow(_uses, _last?.HooksInstalled == true);

    private int BodyHeight(string body, int width) => Rich.Measure([new Run(body, L.T.Body, L.P.Text2)], width).Height;

    /// <summary>Every sentence the last step can have under its title: its room is the tallest's from the start.</summary>
    private static IEnumerable<string> TryBodies() =>
    [
        WindowText.DoneBody,
        .. from at in Enum.GetValues<DuckAt>() from mode in Enum.GetValues<MusicMode>() select WindowText.TryLead(at, mode),
    ];

    /// <summary>The two things to do in the last step, and where the second is done.</summary>
    private static (string Name, string Detail)[] ToDo(SetupUses uses, string? playing) =>
    [
        (WindowText.TryPlay, WindowText.TryPlayDetail(playing)),
        (WindowText.TrySend, WindowText.TrySendDetail(uses)),
    ];

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Place(Width, Height);
        Tint();
    }

    /// <summary>
    /// What stands on the page takes the page's colour; the welcome's two buttons stand on
    /// its card, whose colour fades, and take the colour it has where they are.
    /// </summary>
    public override void Tint()
    {
        base.Tint();
        if (_step != SetupStep.Welcome) return;
        foreach (var button in new[] { _next, _skip })
            button.BackColor = Cover.ColorAt(L.P, _card, new Point(button.Left + button.Width / 2, button.Top + button.Height / 2));
    }

    /// <summary>
    /// Places the step's controls and texts in the page's height. The welcome is two cards
    /// side by side. In every other step the column of steps is on the left, the title at
    /// the top and the buttons at the bottom, and what is between them is the step's own.
    /// </summary>
    private void Place(int width, int height)
    {
        var S = L.S;
        var gap = S(12);

        if (_step == SetupStep.Welcome)
        {
            // The heading and its sentence in the card on the left, in the middle of what is
            // under the mark; the demo in the card on the right.
            var (left, right) = Cover.Columns(L, width, height);
            _card = left;
            _demo.Bounds = right;
            var pad = S(Cover.Pad);
            _textLeft = pad;
            _textWidth = Math.Min(left.Width - pad * 2, S(560));
            var body = BodyHeight(WindowText.WelcomeBody, _textWidth);
            var heading = Cover.HeadingHeight(L, WelcomeLines, _textWidth);
            var next = _next.Natural;
            var skip = _skip.Natural;
            var block = heading + S(12) + body + S(28) + next.Height;
            _textTop = Math.Max(pad + S(36) + S(24), (height - block) / 2);
            var buttons = _textTop + heading + S(12) + body + S(28);
            _next.Bounds = new Rectangle(pad, buttons, next.Width, next.Height);
            _skip.Bounds = new Rectangle(_next.Right + S(12), buttons + (next.Height - skip.Height) / 2, skip.Width, skip.Height);
            return;
        }

        // The steps down the left, and Skip at the column's foot where Settings has Quit.
        var rail = S(Rail);
        var steps = Steps();
        for (var i = 0; i < steps.Count; i++)
            _items[steps[i]].Bounds = new Rectangle(0, i * S(52 + 4), rail, S(52));
        var foot = _footer.HeightFor(rail);
        _footer.Bounds = new Rectangle(0, height - foot, rail, foot);
        var skipSize = _skip.Natural;
        _skip.Bounds = new Rectangle(0, height - foot - S(8) - skipSize.Height, skipSize.Width, skipSize.Height);

        // The question and a sentence under it; Back and Next at the bottom right.
        var x = rail + S(RailGap);
        var pane = Math.Max(S(320), width - x);
        _textLeft = x;
        _textTop = 0;
        _textWidth = pane;
        // The last step's sentence becomes another when the music goes down: its room is the
        // tallest's from the start, so what is under it stays where it is at that moment.
        var sentence = _step == SetupStep.Try ? TryBodies().Max(b => BodyHeight(b, pane)) : BodyHeight(Body(), pane);
        var top = L.T.Subtitle.Height + S(4) + sentence + S(20);
        var nextSize = _next.Natural;
        var backSize = _back.Natural;
        var bottom = height - S(32);
        _next.Bounds = new Rectangle(x + pane - nextSize.Width, bottom, nextSize.Width, nextSize.Height);
        _back.Bounds = new Rectangle(_next.Left - S(8) - backSize.Width, bottom, backSize.Width, backSize.Height);
        var room = Math.Max(0, bottom - S(20) - top);
        var area = new Rectangle(x, top, pane, room);

        switch (_step)
        {
            case SetupStep.Where:
                PlaceRows(area, [_code, _desktop, _browser], 3, t => ((ChoiceTile)t).Least);
                break;
            case SetupStep.When:
                PlaceUnderThePicture(area, _whenDone, _asArrives);
                break;
            case SetupStep.What:
                PlaceUnderThePicture(area, _turnDown, _pause);
                break;
            case SetupStep.Connect:
                var tiles = ConnectTiles();
                PlaceRows(area, tiles, tiles.Count == 4 ? 2 : 3, t => ((SettingTile)t).Least);
                foreach (var tile in tiles) tile.PerformLayout();
                break;
            case SetupStep.Try:
                // What Viblyy has seen is the picture; what the person does is the two tiles
                // under it; the hint, once it is due, in a line under both.
                var half = (pane - gap) / 2;
                var tall = ToDo(SetupUses.Everything, null).Max(item =>
                    S(16) + Math.Max(S(32), L.T.BodyStrong.Height + S(4) + Rich.Measure([new Run(item.Detail, L.T.Caption, L.P.Text3)], half - S(32) - S(32 + 12)).Height) + S(16));
                var hint = ShowSlowHint ? S(12) + Rich.Measure([new Run(SlowHint(), L.T.Caption, L.P.Text2)], pane).Height : 0;
                var tilesTop = area.Bottom - hint - tall;
                _picture = new Rectangle(x, top, pane, Math.Max(S(96), tilesTop - gap - top));
                _toDo[0] = new Rectangle(x, tilesTop, half, tall);
                _toDo[1] = new Rectangle(x + half + gap, tilesTop, pane - half - gap, tall);
                _hintTop = tilesTop + tall + S(12);
                break;
        }
    }

    /// <summary>
    /// Tiles in the two rows a step has room for, as on Settings' pages. Both rows are kept
    /// whether or not the second has a tile, so a tile is the same height in every step; a
    /// row is no taller than a tile still reads as one thing at.
    /// </summary>
    private void PlaceRows(Rectangle area, IReadOnlyList<Control> tiles, int perRow, Func<Control, Func<int, int>> least)
    {
        var gap = L.S(12);
        var rows = (tiles.Count + perRow - 1) / perRow;
        for (var r = 0; r < rows; r++)
        {
            var count = Math.Min(perRow, tiles.Count - r * perRow);
            var w = (area.Width - gap * (count - 1)) / count;
            var h = Math.Min((area.Height - gap) / 2, L.S(260));
            for (var c = 0; c < count; c++) h = Math.Max(h, least(tiles[r * perRow + c])(w));
            for (var c = 0; c < count; c++)
            {
                var tile = tiles[r * perRow + c];
                var x = area.X + c * (w + gap);
                // The last in a row takes what the division left over, so the right edge is one line.
                tile.Bounds = new Rectangle(x, area.Y + r * (h + gap), c == count - 1 ? area.Right - x : w, h);
            }
        }
    }

    /// <summary>"When" and "What": Settings' picture of one answer, and under it the two answers it draws.</summary>
    private void PlaceUnderThePicture(Rectangle area, ChoiceTile first, ChoiceTile second)
    {
        var gap = L.S(12);
        var half = (area.Width - gap) / 2;
        var tall = Math.Max(first.Least(half), second.Least(half));
        _how.Bounds = new Rectangle(area.X, area.Y, area.Width, Math.Max(L.S(120), area.Height - gap - tall));
        _how.Tint();
        first.Bounds = new Rectangle(area.X, area.Bottom - tall, half, tall);
        second.Bounds = new Rectangle(area.X + half + gap, area.Bottom - tall, area.Width - half - gap, tall);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = L.P;
        var g = e.Graphics;
        var S = L.S;
        var x = _textLeft;
        var y = _textTop;

        if (_step == SetupStep.Welcome)
        {
            Cover.Paint(g, L, _card);
            Cover.Heading(g, L, WelcomeLines, new Point(x, y), _textWidth);
            y += Cover.HeadingHeight(L, WelcomeLines, _textWidth) + S(12);
            Rich.Draw(g, [new Run(Body(), L.T.Body, p.Text2)], _textWidth, new Point(x, y));
            return;
        }

        TextRenderer.DrawText(g, Title(), L.T.Subtitle, new Point(x, y), p.Text, TextFormatFlags.NoPadding);
        y += L.T.Subtitle.Height + S(4);
        Rich.Draw(g, [new Run(Body(), L.T.Body, p.Text2)], _textWidth, new Point(x, y));

        if (_step == SetupStep.Try) DrawTry(g);
    }

    // The last step. What Viblyy has seen is the picture: one line that names what is still
    // missing, over the welcome's old curve, lit as far as things have come. What the person
    // does is the two tiles under it, numbered: 1 and 2, not rings, which read as boxes to
    // tick (2026-10-08). A number becomes a tick once Viblyy knows it was done: the music as
    // soon as it plays, by its name, and before any message (2026-10-08: it stayed a number
    // until the answer, and read as if nothing had heard the music); the message when Claude
    // is seen. The music's tick is the moment's, and goes again if the music stops before
    // the answer: then there is nothing to turn down.
    private void DrawTry(Graphics g)
    {
        var p = L.P;
        var S = L.S;
        var playing = _last?.Playing;
        var done = new[] { _tried || playing is not null, _claudeSeen || _tried };
        var items = ToDo(_uses, _tried ? null : playing);
        for (var i = 0; i < items.Length; i++)
        {
            var (name, detail) = items[i];
            var tile = _toDo[i];
            Shapes.Fill(g, tile, S(8), p.Card, p.Line);
            var disc = new Rectangle(tile.X + S(16), tile.Y + (tile.Height - S(32)) / 2, S(32), S(32));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(done[i] ? p.Ok : Shapes.Mix(p.Card, p.BrandInk, p.IsDark ? 0.22f : 0.12f)))
                g.FillEllipse(fill, disc);
            g.SmoothingMode = SmoothingMode.None;
            if (done[i]) Shapes.Glyph(g, Glyph.Check, L.T.SmallIcons, p.IsDark ? p.Page : Color.White, disc);
            else
                TextRenderer.DrawText(g, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), L.T.BodyStrong, disc, p.IsDark ? p.Text : p.BrandInk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var textX = disc.Right + S(12);
            var textW = tile.Right - S(16) - textX;
            Run[] line = [new Run(detail, L.T.Caption, p.Text3)];
            var textY = tile.Y + (tile.Height - L.T.BodyStrong.Height - S(4) - Rich.Measure(line, textW).Height) / 2;
            TextRenderer.DrawText(g, name, L.T.BodyStrong, new Point(textX, textY), p.Text, TextFormatFlags.NoPadding);
            Rich.Draw(g, line, textW, new Point(textX, textY + L.T.BodyStrong.Height + S(4)));
        }

        var panel = _picture;
        Shapes.Fill(g, panel, S(8), p.Card, p.Line);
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
        // No taller than its width bears: stretched to the room, a curve is a cliff.
        var shape = Math.Min(curve.Height, curve.Width * 9 / 20);
        if (shape > S(48))
            DrawIntroCurve(g, new Rectangle(curve.X, curve.Y + (curve.Height - shape) / 2, curve.Width, shape),
                lit: _tried ? 4 : playing is not null ? 2 : 0, answered: _claudeSeen || _tried, sent: false);

        if (ShowSlowHint)
            Rich.Draw(g, [new Run(SlowHint(), L.T.Caption, p.Text2)], _textWidth, new Point(_textLeft, _hintTop));
    }

    // Up, down when Claude answers, up again when you send: the whole product in one line.
    // In the last step it is lit only as far as things have come: of its six points, the
    // two before the drop while music plays and the four through the quiet once it went down
    // (lit), and the dot where Claude answers once Claude does.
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
}
