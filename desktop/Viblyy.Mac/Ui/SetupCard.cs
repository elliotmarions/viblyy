using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Viblyy.Mac.Ui;

/// <summary>
/// One answer among a few, drawn as a card: the Windows ChoiceTile. A picture or an icon, a
/// name, a line under it, and a tick in the corner once chosen. Several can be on (a check
/// box to VoiceOver) or one of them (a radio button). A ToggleButton underneath, so the
/// keyboard and the focus ring are the system's.
///
/// As tall as the step has room for, and drawn a size up from a row of Settings, as the
/// Windows tile is once it is given the room: the setup's card is every step's height
/// (<see cref="SetupCard"/>), and at its least height a tile would be lost in it. The name
/// and its line stand at the bottom; what is above them is the picture's.
/// </summary>
public sealed class ChoiceTile : ToggleButton
{
    private readonly Palette _p;
    private readonly string _title;
    private readonly string _detail;
    private readonly string? _icon;
    private readonly Func<bool, Control>? _picture;
    private Border? _face;
    private Border? _mark;
    private ContentControl? _pictureHost;

    public ChoiceTile(Palette p, string title, string detail, string? icon = null, Func<bool, Control>? picture = null, bool multi = false)
    {
        _p = p;
        _title = title;
        _detail = detail;
        _icon = icon;
        _picture = picture;
        Multi = multi;
        Avalonia.Automation.AutomationProperties.SetName(this, title);
        Template = new FuncControlTemplate<ChoiceTile>((t, _) => t.Build());
    }

    public bool Multi { get; }

    /// <summary>Raised by a click or a key, never by setting IsChecked from code.</summary>
    public event EventHandler? Chosen;

    public bool On
    {
        get => IsChecked == true;
        set => IsChecked = value;
    }

    // A radio button is not unchosen by choosing it again.
    protected override void Toggle()
    {
        if (!Multi && On) return;
        base.Toggle();
        Chosen?.Invoke(this, EventArgs.Empty);
    }

    private Control Build()
    {
        _pictureHost = new ContentControl
        {
            MinHeight = 56,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = _picture is null ? VerticalAlignment.Top : VerticalAlignment.Stretch,
        };
        _mark = new Border { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(_pictureHost);
        Grid.SetColumn(_mark, 1);
        top.Children.Add(_mark);

        var name = new TextBlock { Text = _title, FontSize = Ramp.Subtitle, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(_p.Text), Margin = new Thickness(0, 12, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        // Room for two lines whether or not the line is that long, so the names stand on one
        // line across the row when the tile beside it has a line more.
        var detail = Ramp.Text(_detail, Ramp.Body, _p.Text2, wrap: true);
        detail.MinHeight = Ramp.Line(Ramp.Body) * 2;
        var rows = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        rows.Children.Add(top);
        Grid.SetRow(name, 1);
        rows.Children.Add(name);
        Grid.SetRow(detail, 2);
        rows.Children.Add(detail);

        _face = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(20), Child = rows };
        Paint();
        return _face;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty || change.Property == IsPointerOverProperty) Paint();
    }

    private void Paint()
    {
        if (_face is null || _mark is null || _pictureHost is null) return;
        var p = _p;
        _face.Background = new SolidColorBrush(On ? Palette.Mix(p.Card, p.BrandInk, p.IsDark ? 0.10 : 0.05) : IsPointerOver ? p.CardHover : p.Card);
        _face.BorderBrush = new SolidColorBrush(On ? p.BrandInk : p.Line);
        _face.BorderThickness = new Thickness(On ? 2 : 1);
        _face.Padding = new Thickness(On ? 19 : 20);
        _pictureHost.Content = _picture is not null ? _picture(On)
            : _icon is not null ? new Border
            {
                Width = 56,
                Height = 56,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(p.ClaudeSoft),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(_icon, p.Claude, 28) },
            }
            : null;
        // A tick in a filled square or circle once chosen, an empty ring before: the one sign of
        // the choice that does not depend on seeing the border's colour.
        _mark.CornerRadius = new CornerRadius(Multi ? 4 : 10);
        _mark.Background = On ? new SolidColorBrush(p.IsDark ? p.BrandInk : p.Brand) : Brushes.Transparent;
        _mark.BorderBrush = new SolidColorBrush(p.Text3);
        _mark.BorderThickness = new Thickness(On ? 0 : 1);
        _mark.Child = On ? new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, p.IsDark ? p.Page : p.OnBrand, 14) } : null;
    }
}

/// <summary>
/// The first start, on Now: the welcome, where Claude is used, when and how the music goes
/// down, connecting what needs it, and the music really going down once. The steps and which
/// of them are shown are <see cref="Setup"/>'s; this card draws them. The Windows SetupCard,
/// with a Mac's words (MacText): its menu bar, its Accessibility permission, its players.
///
/// Every choice is saved the moment it is made, so a setup left halfway still counts, and the
/// last step is proved by the music itself rather than by a tour of Settings.
///
/// The card is as tall as its tallest step, whichever is shown (<see cref="Tallest"/>), as on
/// Windows since 2026-10-08: there every step after the welcome had to be scrolled, and here
/// the window grew from one step to the next and took Back and Next with it. With one height
/// the window is fitted once, and the buttons stay where they were.
/// </summary>
public sealed class SetupCard : Border
{
    private readonly Palette _p;
    private readonly WindowActions _do;
    private readonly Action<SetupUses?> _finish;
    private readonly List<Action> _refresh = [];

    private SetupStep _step = SetupStep.Welcome;
    private SetupUses _uses = SetupUses.None;
    private DateTimeOffset _tryFrom;
    private bool _claudeSeen, _tried;
    private WindowView _last;

    /// <summary>How long the last step waits before it says what usually stands in the way.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(45);

    public SetupCard(Palette p, WindowView state, WindowActions actions, Action<SetupUses?> finish)
    {
        _p = p;
        _last = state;
        _do = actions;
        _finish = finish;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(32);
        Margin = new Thickness(0, 0, 0, 20);
        ShowStep();
    }

    public SetupStep Step => _step;

    public SetupUses Uses => _uses;

    /// <summary>A step was shown: the window fits its height to it.</summary>
    public event Action? StepShown;

    /// <summary>For the screenshots: a step as it looks with these answers.</summary>
    public void Show(SetupStep step, SetupUses uses)
    {
        _uses = uses;
        if (step == _step) ShowStep();
        else Go(step);
    }

    /// <summary>For the screenshots: the last step as far as it has come, without a Claude or a player.</summary>
    public void ShowTried(bool claudeSeen, bool tried, bool slow)
    {
        _claudeSeen = claudeSeen;
        _tried = tried;
        if (slow) _tryFrom = _last.Now - Slow - TimeSpan.FromSeconds(1);
        ShowStep();
    }

    /// <summary>The app's latest state, once a second while the window is open.</summary>
    public void Refresh(WindowView state)
    {
        _last = state;
        if (_step == SetupStep.Try)
        {
            // Once seen, each stays ticked: the music coming back up at the next send is not a failure.
            var tried = _tried || Setup.Tried(state.Data.Dips, _tryFrom);
            var claude = _claudeSeen || tried || state.View.Sessions.Any(s => s.LastSeen >= _tryFrom);
            // Every other second while the music has not gone down, the players are asked
            // whether one is playing (MacHost.LookForMusic): the answer is in a later state.
            if (!tried && state.Now.Second % 2 == 0) _do.LookForMusic();
            if (claude != _claudeSeen || tried != _tried || (ShowSlowHint && !_slowShown) || state.Playing != _playingShown)
            {
                _claudeSeen = claude;
                _tried = tried;
                ShowStep();
                return;
            }
        }
        foreach (var piece in _refresh) piece();
    }

    private bool _slowShown;
    private string? _playingShown;

    private bool ShowSlowHint => _step == SetupStep.Try && !_tried && _last.Now - _tryFrom > Slow;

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
            _tryFrom = _last.Now;
            _claudeSeen = _tried = false;
        }
        ShowStep();
    }

    private DuckAt CurrentDuckAt => _last.View.DuckAt;

    private static string Title(SetupStep step, bool tried) => step switch
    {
        SetupStep.Welcome => $"{WindowText.WelcomeHeading1} {WindowText.WelcomeHeading2}",
        SetupStep.Where => WindowText.WhereTitle,
        SetupStep.When => WindowText.WhenTitle,
        SetupStep.What => WindowText.WhatTitle,
        SetupStep.Connect => WindowText.ConnectTitle,
        _ => tried ? WindowText.DoneTitle : WindowText.TryTitle,
    };

    private string Body(SetupStep step, SetupUses uses, bool tried) => step switch
    {
        SetupStep.Welcome => WindowText.WelcomeBody,
        SetupStep.Where => WindowText.WhereBody,
        SetupStep.When => WindowText.WhenBody(uses),
        SetupStep.What => WindowText.WhatBody,
        SetupStep.Connect => MacText.ConnectBody,
        _ => tried ? MacText.DoneBody : MacText.TryLead(CurrentDuckAt, Prefs.ReadMode()),
    };

    /// <summary>The step, made again: a step is changed seldom, and made whole it is simpler than one that hides pieces.</summary>
    private void ShowStep()
    {
        _refresh.Clear();
        _slowShown = ShowSlowHint;
        _playingShown = _last.Playing;
        Dispatcher.UIThread.Post(() => StepShown?.Invoke());
        Avalonia.Automation.AutomationProperties.SetName(this, Title(_step, _tried));
        Child = Compose(_step, _uses, _claudeSeen, _tried, _slowShown, _last.Playing, _refresh);
    }

    private double _tallest;
    private (double Width, bool Allowed, string? Locale, bool Linked, bool Hooks)? _tallestFor;

    /// <summary>
    /// As tall as the tallest step at this width, whichever is shown. The window is no longer
    /// fitted to the card (it is 1120 x 630 whatever it shows), and with one height for every
    /// step Back and Next stay where they were through the whole setup.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        if (double.IsInfinity(availableSize.Width)) return size;
        return new Size(size.Width, Math.Max(size.Height, Tallest(availableSize.Width)));
    }

    /// <summary>
    /// What the card needs for its tallest step, whatever was answered before it: each step
    /// is made as it would stand with everything ticked — every row of the Connect step, the
    /// longest sentence "When" opens with — and the last one both with its hint and as it
    /// ends, and each is measured at the card's width. Made again only when the width or what
    /// the Connect step's rows say has changed.
    /// </summary>
    private double Tallest(double width)
    {
        var key = (width, _last.DesktopAllowed, _last.ClaudeLocale, _last.BrowserLinked, _last.HooksInstalled);
        if (_tallestFor == key) return _tallest;

        var inner = Math.Max(0, width - Padding.Left - Padding.Right - BorderThickness.Left - BorderThickness.Right);
        var all = SetupUses.Everything;
        Control[] steps =
        [
            Compose(SetupStep.Welcome, all, false, false, false, null, []),
            Compose(SetupStep.Where, all, false, false, false, null, []),
            Compose(SetupStep.When, all, false, false, false, null, []),
            Compose(SetupStep.What, all, false, false, false, null, []),
            Compose(SetupStep.Connect, all, false, false, false, null, []),
            Compose(SetupStep.Try, all, false, false, slow: true, null, []),
            Compose(SetupStep.Try, all, true, tried: true, false, null, []),
        ];
        var tallest = 0.0;
        foreach (var step in steps)
        {
            step.Measure(new Size(inner, double.PositiveInfinity));
            tallest = Math.Max(tallest, step.DesiredSize.Height);
        }
        _tallestFor = key;
        return _tallest = tallest + Padding.Top + Padding.Bottom + BorderThickness.Top + BorderThickness.Bottom;
    }

    /// <summary>
    /// A step's controls: the title at the top and the buttons at the bottom in every step,
    /// and between them the step's own, given all the room there is. What has to follow the
    /// app's state once a second is added to <paramref name="refresh"/>.
    /// </summary>
    private Control Compose(SetupStep s, SetupUses uses, bool claudeSeen, bool tried, bool slow, string? playing, List<Action> refresh)
    {
        var next = new PushButton(_p, s switch
        {
            SetupStep.Welcome => "Set up Viblyy",
            SetupStep.Try => tried ? "Done" : "Finish",
            _ => "Next",
        }, s == SetupStep.Try && !tried ? ButtonKind.Standard : ButtonKind.Primary)
        {
            IsEnabled = s != SetupStep.Where || uses.Any,
        };
        next.Click += (_, _) => Forward();
        var skip = new PushButton(_p, s == SetupStep.Welcome ? "Skip" : "Skip setup", ButtonKind.Subtle) { IsVisible = s != SetupStep.Try };
        skip.Click += (_, _) => _finish(s == SetupStep.Welcome ? null : _uses);

        if (s == SetupStep.Welcome)
        {
            // The heading and its sentence on the left, the curve on the right, as on Windows;
            // in the middle of the card's height, which is a later step's.
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Ramp.Text(WindowText.WelcomeHeading1, Ramp.Title, _p.Text, strong: true, wrap: true),
                    Ramp.Text(WindowText.WelcomeHeading2, Ramp.Title, _p.Text, strong: true, wrap: true),
                    With(Ramp.Text(WindowText.WelcomeBody, Ramp.Body, _p.Text2, wrap: true), new Thickness(0, 8, 0, 24)),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { next, skip } },
                },
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,32,240"), VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(words);
            var curve = new IntroCurve(_p) { Height = 108, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(curve, 2);
            grid.Children.Add(curve);
            return grid;
        }

        var body = Ramp.Text(Body(s, uses, tried), Ramp.Body, _p.Text2, wrap: true);
        body.Margin = new Thickness(0, 0, 0, 24);
        // The last step's sentence becomes a shorter one when the music goes down: its two
        // lines are kept, so the list and the panel stay where they are at that moment.
        if (s == SetupStep.Try) body.MinHeight = Ramp.Line(Ramp.Body) * 2;
        var head = new StackPanel
        {
            Children =
            {
                Ramp.Text(WindowText.StepOf(Setup.Position(s, uses)), Ramp.Caption, _p.BrandInk, strong: true),
                With(Ramp.Text(Title(s, tried), Ramp.Title, _p.Text, strong: true), new Thickness(0, 4, 0, 4)),
                body,
            },
        };

        Control content;
        switch (s)
        {
            case SetupStep.Where:
                var code = new ChoiceTile(_p, WindowText.ClaudeCode, WindowText.WhereCode, Icons.Terminal, multi: true) { On = uses.Code };
                var desktop = new ChoiceTile(_p, WindowText.ClaudeDesktop, MacText.WhereDesktop, Icons.Chat, multi: true) { On = uses.Desktop };
                var browser = new ChoiceTile(_p, WindowText.ClaudeInChrome, WindowText.WhereBrowser, Icons.Globe, multi: true) { On = uses.Browser };
                foreach (var tile in new[] { code, desktop, browser })
                    tile.Chosen += (_, _) =>
                    {
                        _uses = new SetupUses(code.On, desktop.On, browser.On);
                        next.IsEnabled = _uses.Any;
                    };
                content = Tiles(code, desktop, browser);
                break;

            case SetupStep.When:
                var at = CurrentDuckAt;
                var whenDone = new ChoiceTile(_p, WindowText.WhenDone, WindowText.WhenDoneDetail, picture: on => new WhenPicture(_p, on, early: false)) { On = at == DuckAt.WhenDone };
                var asArrives = new ChoiceTile(_p, WindowText.WhenArrives, WindowText.WhenArrivesDetail, picture: on => new WhenPicture(_p, on, early: true)) { On = at == DuckAt.AsItArrives };
                whenDone.Chosen += (_, _) => { asArrives.On = false; _do.SetDuckAt(DuckAt.WhenDone); };
                asArrives.Chosen += (_, _) => { whenDone.On = false; _do.SetDuckAt(DuckAt.AsItArrives); };
                content = Tiles(whenDone, asArrives);
                break;

            case SetupStep.What:
                var mode = Prefs.ReadMode();
                var down = new ChoiceTile(_p, WindowText.WhatDown, WindowText.WhatDownDetail(Prefs.ReadDuckLevel()), picture: on => new WhatPicture(_p, on, pause: false)) { On = mode == MusicMode.TurnDown };
                var pause = new ChoiceTile(_p, WindowText.WhatPause, WindowText.WhatPauseDetail, picture: on => new WhatPicture(_p, on, pause: true)) { On = mode == MusicMode.Pause };
                down.Chosen += (_, _) => { pause.On = false; _do.SetMode(MusicMode.TurnDown); };
                pause.Chosen += (_, _) => { down.On = false; _do.SetMode(MusicMode.Pause); };
                content = Tiles(down, pause);
                break;

            case SetupStep.Connect:
                content = ConnectRows(uses, refresh);
                break;

            default:
                content = TryHalves(uses, claudeSeen, tried, slow, playing, refresh);
                break;
        }

        // Skip on the left and Back and Next on the right, as in a Mac's own assistants too.
        var back = new PushButton(_p, "Back");
        back.Click += (_, _) => Go(Setup.Previous(_step, _uses));
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(0, 32, 0, 0) };
        skip.Margin = new Thickness(-12, 0, 0, 0);
        buttons.Children.Add(skip);
        Grid.SetColumn(back, 2);
        back.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(back);
        Grid.SetColumn(next, 3);
        buttons.Children.Add(next);

        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        page.Children.Add(head);
        Grid.SetRow(content, 1);
        page.Children.Add(content);
        Grid.SetRow(buttons, 2);
        page.Children.Add(buttons);
        return page;
    }

    private static T With<T>(T control, Thickness margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }

    /// <summary>Side by side, the page's width shared out, and as tall as the step has room for.</summary>
    private static Grid Tiles(params ChoiceTile[] tiles)
    {
        var grid = new Grid();
        for (var i = 0; i < tiles.Length; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition(12, GridUnitType.Pixel));
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            Grid.SetColumn(tiles[i], i * 2);
            tiles[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            tiles[i].VerticalAlignment = VerticalAlignment.Stretch;
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    /// <summary>The rows of the Connect step: what was picked, and Open at login for everyone.</summary>
    private Control ConnectRows(SetupUses uses, List<Action> refresh)
    {
        var rows = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        void Row(SettingRow row)
        {
            rows.Children.Add(row);
            refresh.Add(row.Refresh);
        }
        if (uses.Code)
        {
            var connect = new PushButton(_p, "Connect", ButtonKind.Primary);
            connect.Click += (_, _) => { if (!_last.HooksInstalled) _do.ConnectHooks(); };
            Row(new SettingRow(_p, Icons.Terminal, WindowText.ClaudeCode,
                () => _last.HooksInstalled ? ("Connected", true) : (WindowText.ConnectHint, false), connect));
            refresh.Add(() =>
            {
                connect.Text = _last.HooksInstalled ? "Connected" : "Connect";
                connect.IsEnabled = !_last.HooksInstalled;
            });
        }
        if (uses.Desktop)
        {
            var allow = new PushButton(_p, "Allow…", ButtonKind.Primary);
            allow.Click += (_, _) => _do.AllowDesktop();
            Row(new SettingRow(_p, Icons.Chat, WindowText.ClaudeDesktop, () => MacText.DesktopSetup(_last.DesktopAllowed, _last.ClaudeLocale), allow));
            refresh.Add(() => allow.IsVisible = !_last.DesktopAllowed);
        }
        if (uses.Browser)
        {
            var linked = Ramp.Text("", Ramp.Body, _p.Text2);
            Row(new SettingRow(_p, Icons.Globe, WindowText.BrowserMusic, () => (WindowText.BrowserHint(_last.BrowserLinked), _last.BrowserLinked), linked));
            refresh.Add(() =>
            {
                linked.Text = WindowText.BrowserStatus(_last.BrowserLinked);
                linked.Foreground = new SolidColorBrush(_last.BrowserLinked ? _p.Ok : _p.Text2);
            });
        }
        var login = new Toggle(_p, "Open at login", _last.OpenAtLogin);
        login.IsCheckedChanged += (_, _) => _do.SetOpenAtLogin(login.On);
        Row(new SettingRow(_p, Icons.Power, "Open at login", () => (MacText.LoginHint, false), login));
        foreach (var piece in refresh) piece();
        return rows;
    }

    // The last step, in two halves that cannot be taken for each other, as on Windows since
    // 2026-10-08. Until then it was two rings that ticked themselves, and they read as boxes
    // to tick. On the left what the person does, as a numbered list. On the right what Viblyy
    // has seen of it: one line that names what is still missing, over the welcome's curve,
    // lit as far as things have come. A number becomes a tick once Viblyy knows it was done:
    // the music as soon as Spotify or Apple Music says it is playing, by its name and before
    // any message; the message when Claude is seen. The music's tick is the moment's, and
    // goes again if the music stops before the answer: then there is nothing to turn down.
    private Control TryHalves(SetupUses uses, bool claudeSeen, bool tried, bool slow, string? playing, List<Action> refresh)
    {
        var p = _p;
        var done = new[] { tried || playing is not null, claudeSeen || tried };
        (string Name, string Detail)[] items =
        [
            (WindowText.TryPlay, MacText.TryPlayDetail(tried ? null : playing)),
            (WindowText.TrySend, WindowText.TrySendDetail(uses)),
        ];
        var list = new StackPanel { Spacing = 24 };
        for (var i = 0; i < items.Length; i++)
        {
            var disc = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(done[i] ? p.Ok : Palette.Mix(p.Card, p.BrandInk, p.IsDark ? 0.22 : 0.12)),
                Child = done[i]
                    ? new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, p.IsDark ? p.Page : Colors.White, 14) }
                    : new TextBlock
                    {
                        Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        FontSize = Ramp.Body,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(p.IsDark ? p.Text : p.BrandInk),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
            };
            var words = new StackPanel
            {
                Margin = new Thickness(16, 2, 0, 0),
                Children =
                {
                    Ramp.Text(items[i].Name, Ramp.Subtitle, p.Text, strong: true),
                    With(Ramp.Text(items[i].Detail, Ramp.Body, p.Text2, wrap: true), new Thickness(0, 2, 0, 0)),
                },
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Children.Add(disc);
            Grid.SetColumn(words, 1);
            row.Children.Add(words);
            list.Children.Add(row);
        }

        // The line names what is still missing: the music first, then the message. With the
        // extension linked the music may be a tab's, which nothing says before an answer, so
        // the music is then not called missing.
        var mode = Prefs.ReadMode();
        var (text, reached) = tried ? (WindowText.TryMusicDone(mode), true)
            : claudeSeen ? (WindowText.TryClaudeSeen, true)
            : playing is null && !_last.BrowserLinked ? (WindowText.TryMusicMissing, false)
            : (WindowText.TryClaudeWaiting, false);
        Control sign;
        if (tried)
            sign = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(p.Ok),
                Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, p.IsDark ? p.Page : Colors.White, 14) },
            };
        else
        {
            // A dot that beats once a second, with the app's own tick: Viblyy is listening.
            var dot = new Ellipse { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            void Beat()
            {
                var beat = _last.Now.Second % 2 == 0;
                dot.Width = dot.Height = beat ? 10 : 8;
                dot.Fill = new SolidColorBrush(claudeSeen ? p.BrandInk : beat ? p.Text2 : p.Text3);
            }
            Beat();
            refresh.Add(Beat);
            sign = new Panel { Width = 20, Height = 20, Children = { dot } };
        }
        var words2 = Ramp.Text(text, Ramp.Body, reached ? p.Text : p.Text2, strong: reached);
        words2.VerticalAlignment = VerticalAlignment.Center;
        words2.Margin = new Thickness(8, 0, 0, 0);
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        status.Children.Add(sign);
        Grid.SetColumn(words2, 1);
        status.Children.Add(words2);

        var curve = new IntroCurve(_p)
        {
            Lit = tried ? 4 : playing is not null ? 2 : 0,
            Answered = claudeSeen || tried,
            Sent = false,
            Shaped = true,
            MinHeight = 96,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var shown = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        shown.Children.Add(status);
        Grid.SetRow(curve, 1);
        shown.Children.Add(curve);
        // The panel: a darker inset, so it reads as something shown, not something to press.
        var panel = new Border
        {
            Background = new SolidColorBrush(p.Page),
            BorderBrush = new SolidColorBrush(p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            MinHeight = 200,
            Child = shown,
        };

        var halves = new Grid();
        halves.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        halves.ColumnDefinitions.Add(new ColumnDefinition(48, GridUnitType.Pixel));
        halves.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = 340 });
        halves.Children.Add(list);
        Grid.SetColumn(panel, 2);
        halves.Children.Add(panel);
        if (!slow) return halves;

        // The hint, once it is due, in a line under both halves.
        var hint = With(Ramp.Text(MacText.TrySlow(uses, _last.HooksInstalled), Ramp.Caption, p.Text2, wrap: true), new Thickness(0, 16, 0, 0));
        var both = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        both.Children.Add(halves);
        Grid.SetRow(hint, 1);
        both.Children.Add(hint);
        return both;
    }
}

/// <summary>
/// Up, down when Claude answers, up again when you send: the whole product in one line. The
/// Windows DrawIntroCurve. The welcome draws it whole; the setup's last step lights it only as
/// far as things have come.
/// </summary>
public sealed class IntroCurve(Palette p) : Control
{
    /// <summary>How many of its six points are lit: two is the stretch before the drop, four through the quiet after it.</summary>
    public int Lit { get; init; } = 6;

    /// <summary>The dot where Claude answers, and the one where the person sends.</summary>
    public bool Answered { get; init; } = true;

    public bool Sent { get; init; } = true;

    /// <summary>No taller than its width bears, in the middle of the room it is given: stretched to a tall room, a curve is a cliff.</summary>
    public bool Shaped { get; init; }

    public override void Render(DrawingContext g)
    {
        var height = Shaped ? Math.Min(Bounds.Height, Bounds.Width * 9 / 20) : Bounds.Height;
        using var moved = g.PushTransform(Matrix.CreateTranslation(0, (Bounds.Height - height) / 2));
        var r = new Rect(0, 0, Bounds.Width, height);
        double X(double f) => r.X + f * r.Width;
        var caption = Words("Claude answers", p.Text2, strong: true);
        double top = r.Height * 0.2, low = r.Height * 0.73, bottom = r.Bottom - caption.Height - 4;
        Point[] points = [new(X(0), top), new(X(0.315), top), new(X(0.33), low), new(X(0.655), low), new(X(0.67), top), new(X(1), top)];
        g.DrawGeometry(new SolidColorBrush(p.CurveFill), null, Shape(points.Append(new Point(X(1), bottom)).Append(new Point(X(0), bottom)), close: true));
        g.DrawGeometry(null, new Pen(new SolidColorBrush(Lit == points.Length ? p.BrandInk : p.Line2), 2, lineJoin: PenLineJoin.Round), Shape(points, close: false));
        // A pixel thicker than the unlit: at two it was hard to tell from it.
        if (Lit is > 1 and < 6)
            g.DrawGeometry(null, new Pen(new SolidColorBrush(p.BrandInk), 3, lineJoin: PenLineJoin.Round), Shape(points[..Lit], close: false));
        var dot = new SolidColorBrush(p.Text);
        var unlit = new SolidColorBrush(p.Text3);
        g.DrawEllipse(Answered ? dot : unlit, null, new Point(X(0.3225), (top + low) / 2), 4, 4);
        g.DrawEllipse(Sent ? dot : unlit, null, new Point(X(0.6625), (top + low) / 2), 4, 4);
        g.DrawText(caption, new Point(Math.Max(0, X(0.31) - caption.Width), r.Bottom - caption.Height));
        g.DrawText(Words("You send", p.Text2, strong: true), new Point(X(0.69), r.Bottom - caption.Height));
        var read = Words("you read", p.Text3);
        g.DrawText(read, new Point(X(0.4925) - read.Width / 2, low - read.Height - 2));
    }

    internal static FormattedText Words(string text, Color ink, bool strong = false) => new(
        text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily.Default, FontStyle.Normal, strong ? FontWeight.SemiBold : FontWeight.Normal),
        Ramp.Caption, new SolidColorBrush(ink));

    internal static StreamGeometry Shape(IEnumerable<Point> points, bool close)
    {
        var geometry = new StreamGeometry();
        using var c = geometry.Open();
        var first = true;
        foreach (var pt in points)
        {
            if (first) c.BeginFigure(pt, close);
            else c.LineTo(pt);
            first = false;
        }
        c.EndFigure(close);
        return geometry;
    }

    /// <summary>
    /// The room a tile's picture is drawn in: no taller than its width bears, in the middle of
    /// what the tile gives it. The tiles are as tall as their step has room for.
    /// </summary>
    internal static (double Offset, double Height) Room(Size bounds)
    {
        var height = Math.Min(bounds.Height, bounds.Width * 9 / 20);
        return ((bounds.Height - height) / 2, height);
    }
}

/// <summary>The answer being written is the shaded stretch; the music drops at its start or its end.</summary>
public sealed class WhenPicture(Palette p, bool on, bool early) : Control
{
    public override void Render(DrawingContext g)
    {
        var (offset, height) = IntroCurve.Room(Bounds.Size);
        using var moved = g.PushTransform(Matrix.CreateTranslation(0, offset));
        var r = new Rect(0, 0, Bounds.Width, height);
        double X(double f) => r.X + f * r.Width;
        double top = 8, low = r.Height - 20;
        const double from = 0.22, to = 0.72;
        g.FillRectangle(new SolidColorBrush(Palette.Mix(p.CurveFill, p.Line2, 0.5)), new Rect(X(from), 0, X(to) - X(from), r.Height - 14));
        var label = IntroCurve.Words("answer", p.Text3);
        g.DrawText(label, new Point((X(from) + X(to)) / 2 - label.Width / 2, r.Height - label.Height));
        var drop = early ? from : to;
        g.DrawGeometry(null, new Pen(new SolidColorBrush(on ? p.BrandInk : p.Text3), 2, lineJoin: PenLineJoin.Round),
            IntroCurve.Shape([new(X(0), top), new(X(drop), top), new(X(drop) + 6, low), new(X(1), low)], close: false));
    }
}

/// <summary>Turned down is a lower line that goes on; paused is a line that stops, with the pause sign.</summary>
public sealed class WhatPicture(Palette p, bool on, bool pause) : Control
{
    public override void Render(DrawingContext g)
    {
        var (offset, height) = IntroCurve.Room(Bounds.Size);
        using var moved = g.PushTransform(Matrix.CreateTranslation(0, offset));
        var r = new Rect(0, 0, Bounds.Width, height);
        double X(double f) => r.X + f * r.Width;
        double top = 8, low = r.Height * 0.62, floor = r.Height - 4;
        var ink = new SolidColorBrush(on ? p.BrandInk : p.Text3);
        var pen = new Pen(ink, 2, lineJoin: PenLineJoin.Round);
        if (pause)
        {
            g.DrawGeometry(null, pen, IntroCurve.Shape([new(X(0), top), new(X(0.4), top), new(X(0.4) + 6, floor), new(X(0.55), floor)], close: false));
            // The pause sign where the music would have gone on, growing with the picture.
            var mid = (top + floor) / 2;
            var bar = Math.Max(20, r.Height * 0.3);
            var wide = bar / 4;
            g.FillRectangle(ink, new Rect(X(0.62) + 8, mid - bar / 2, wide, bar), 1.5f);
            g.FillRectangle(ink, new Rect(X(0.62) + 8 + wide * 2.2, mid - bar / 2, wide, bar), 1.5f);
            return;
        }
        g.DrawGeometry(null, pen, IntroCurve.Shape([new(X(0), top), new(X(0.4), top), new(X(0.4) + 6, low), new(X(1), low)], close: false));
    }
}
