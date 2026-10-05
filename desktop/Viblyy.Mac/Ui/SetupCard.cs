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
        _pictureHost = new ContentControl { Height = _picture is null ? 32 : 56, HorizontalAlignment = HorizontalAlignment.Stretch };
        _mark = new Border { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(_pictureHost);
        Grid.SetColumn(_mark, 1);
        top.Children.Add(_mark);
        _face = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Children =
                {
                    top,
                    new TextBlock { Text = _title, FontSize = Ramp.Body, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(_p.Text), Margin = new Thickness(0, 12, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis },
                    Ramp.Text(_detail, Ramp.Caption, _p.Text2, wrap: true),
                },
            },
        };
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
        _face.Padding = new Thickness(On ? 15 : 16);
        _pictureHost.Content = _picture is not null ? _picture(On)
            : _icon is not null ? new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(p.ClaudeSoft),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(_icon, p.Claude) },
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

    /// <summary>The app's latest state, once a second while the window is open.</summary>
    public void Refresh(WindowView state)
    {
        _last = state;
        if (_step == SetupStep.Try)
        {
            // Once seen, each stays ticked: the music coming back up at the next send is not a failure.
            var tried = _tried || Setup.Tried(state.Data.Dips, _tryFrom);
            var claude = _claudeSeen || tried || state.View.Sessions.Any(s => s.LastSeen >= _tryFrom);
            if (claude != _claudeSeen || tried != _tried || (ShowSlowHint && !_slowShown))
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
        SetupStep.Connect => MacText.ConnectBody,
        _ => _tried ? MacText.DoneBody : MacText.TryBody(CurrentDuckAt, Prefs.ReadMode()),
    };

    /// <summary>The step, made again: a step is changed seldom, and made whole it is simpler than one that hides pieces.</summary>
    private void ShowStep()
    {
        _refresh.Clear();
        _slowShown = ShowSlowHint;
        Dispatcher.UIThread.Post(() => StepShown?.Invoke());
        Avalonia.Automation.AutomationProperties.SetName(this, Title());
        var s = _step;

        var next = new PushButton(_p, s switch
        {
            SetupStep.Welcome => "Set up Viblyy",
            SetupStep.Try => _tried ? "Done" : "Finish",
            _ => "Next",
        }, s == SetupStep.Try && !_tried ? ButtonKind.Standard : ButtonKind.Primary)
        {
            IsEnabled = s != SetupStep.Where || _uses.Any,
        };
        next.Click += (_, _) => Forward();
        var skip = new PushButton(_p, s == SetupStep.Welcome ? "Skip" : "Skip setup", ButtonKind.Subtle) { IsVisible = s != SetupStep.Try };
        skip.Click += (_, _) => _finish(s == SetupStep.Welcome ? null : _uses);

        if (s == SetupStep.Welcome)
        {
            // The heading and its sentence on the left, the curve on the right, as on Windows.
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
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,32,240") };
            grid.Children.Add(words);
            var curve = new IntroCurve(_p) { Height = 108, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(curve, 2);
            grid.Children.Add(curve);
            Child = grid;
            return;
        }

        var stack = new StackPanel
        {
            Children =
            {
                Ramp.Text(WindowText.StepOf(Setup.Position(s, _uses)), Ramp.Caption, _p.BrandInk, strong: true),
                With(Ramp.Text(Title(), Ramp.Title, _p.Text, strong: true), new Thickness(0, 4, 0, 4)),
                With(Ramp.Text(Body(), Ramp.Body, _p.Text2, wrap: true), new Thickness(0, 0, 0, 24)),
            },
        };

        switch (s)
        {
            case SetupStep.Where:
                var code = new ChoiceTile(_p, WindowText.ClaudeCode, WindowText.WhereCode, Icons.Terminal, multi: true) { On = _uses.Code };
                var desktop = new ChoiceTile(_p, WindowText.ClaudeDesktop, MacText.WhereDesktop, Icons.Chat, multi: true) { On = _uses.Desktop };
                var browser = new ChoiceTile(_p, WindowText.ClaudeInChrome, WindowText.WhereBrowser, Icons.Globe, multi: true) { On = _uses.Browser };
                foreach (var tile in new[] { code, desktop, browser })
                    tile.Chosen += (_, _) =>
                    {
                        _uses = new SetupUses(code.On, desktop.On, browser.On);
                        next.IsEnabled = _uses.Any;
                    };
                stack.Children.Add(Tiles(code, desktop, browser));
                break;

            case SetupStep.When:
                var at = CurrentDuckAt;
                var whenDone = new ChoiceTile(_p, WindowText.WhenDone, WindowText.WhenDoneDetail, picture: on => new WhenPicture(_p, on, early: false)) { On = at == DuckAt.WhenDone };
                var asArrives = new ChoiceTile(_p, WindowText.WhenArrives, WindowText.WhenArrivesDetail, picture: on => new WhenPicture(_p, on, early: true)) { On = at == DuckAt.AsItArrives };
                whenDone.Chosen += (_, _) => { asArrives.On = false; _do.SetDuckAt(DuckAt.WhenDone); };
                asArrives.Chosen += (_, _) => { whenDone.On = false; _do.SetDuckAt(DuckAt.AsItArrives); };
                stack.Children.Add(Tiles(whenDone, asArrives));
                break;

            case SetupStep.What:
                var mode = Prefs.ReadMode();
                var down = new ChoiceTile(_p, WindowText.WhatDown, WindowText.WhatDownDetail(Prefs.ReadDuckLevel()), picture: on => new WhatPicture(_p, on, pause: false)) { On = mode == MusicMode.TurnDown };
                var pause = new ChoiceTile(_p, WindowText.WhatPause, WindowText.WhatPauseDetail, picture: on => new WhatPicture(_p, on, pause: true)) { On = mode == MusicMode.Pause };
                down.Chosen += (_, _) => { pause.On = false; _do.SetMode(MusicMode.TurnDown); };
                pause.Chosen += (_, _) => { down.On = false; _do.SetMode(MusicMode.Pause); };
                stack.Children.Add(Tiles(down, pause));
                break;

            case SetupStep.Connect:
                stack.Children.Add(ConnectRows());
                break;

            case SetupStep.Try:
                stack.Children.Add(Checklist());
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
        stack.Children.Add(buttons);
        Child = stack;
    }

    private static T With<T>(T control, Thickness margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }

    /// <summary>Side by side, the page's width shared out, as the Windows tiles are while they fit.</summary>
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
    private Control ConnectRows()
    {
        var rows = new StackPanel { Spacing = 4 };
        void Row(SettingRow row)
        {
            rows.Children.Add(row);
            _refresh.Add(row.Refresh);
        }
        if (_uses.Code)
        {
            var connect = new PushButton(_p, "Connect", ButtonKind.Primary);
            connect.Click += (_, _) => { if (!_last.HooksInstalled) _do.ConnectHooks(); };
            Row(new SettingRow(_p, Icons.Terminal, WindowText.ClaudeCode,
                () => _last.HooksInstalled ? ("Connected", true) : (WindowText.ConnectHint, false), connect));
            _refresh.Add(() =>
            {
                connect.Text = _last.HooksInstalled ? "Connected" : "Connect";
                connect.IsEnabled = !_last.HooksInstalled;
            });
        }
        if (_uses.Desktop)
        {
            var allow = new PushButton(_p, "Allow…", ButtonKind.Primary);
            allow.Click += (_, _) => _do.AllowDesktop();
            Row(new SettingRow(_p, Icons.Chat, WindowText.ClaudeDesktop, () => MacText.DesktopSetup(_last.DesktopAllowed, _last.ClaudeLocale), allow));
            _refresh.Add(() => allow.IsVisible = !_last.DesktopAllowed);
        }
        if (_uses.Browser)
        {
            var linked = Ramp.Text("", Ramp.Body, _p.Text2);
            Row(new SettingRow(_p, Icons.Globe, WindowText.BrowserMusic, () => (WindowText.BrowserHint(_last.BrowserLinked), _last.BrowserLinked), linked));
            _refresh.Add(() =>
            {
                linked.Text = WindowText.BrowserStatus(_last.BrowserLinked);
                linked.Foreground = new SolidColorBrush(_last.BrowserLinked ? _p.Ok : _p.Text2);
            });
        }
        var login = new Toggle(_p, "Open at login", _last.OpenAtLogin);
        login.IsCheckedChanged += (_, _) => _do.SetOpenAtLogin(login.On);
        Row(new SettingRow(_p, Icons.Power, "Open at login", () => (MacText.LoginHint, false), login));
        foreach (var piece in _refresh) piece();
        return rows;
    }

    // Two lines that tick themselves: Claude answering, then the music going down. Each is a
    // ring until it happens and a tick after, so the last step shows its own progress.
    private Control Checklist()
    {
        var mode = Prefs.ReadMode();
        var list = new StackPanel { Spacing = 4 };
        foreach (var (done, text) in new[]
        {
            (_claudeSeen, _claudeSeen ? WindowText.TryClaudeSeen : WindowText.TryClaudeWaiting),
            (_tried, _tried ? WindowText.TryMusicDone(mode) : WindowText.TryMusicWaiting(mode)),
        })
        {
            var mark = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = done ? new SolidColorBrush(_p.Ok) : Brushes.Transparent,
                Child = done
                    ? new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, _p.IsDark ? _p.Page : Colors.White, 14) }
                    : new Ellipse { Stroke = new SolidColorBrush(_p.Text3), StrokeThickness = 1, StrokeDashArray = [2, 2] },
            };
            var words = Ramp.Text(text, Ramp.Body, done ? _p.Text : _p.Text2, strong: done);
            words.VerticalAlignment = VerticalAlignment.Center;
            words.Margin = new Thickness(12, 0, 0, 0);
            list.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Height = 32, Children = { mark, words } });
        }
        if (ShowSlowHint)
            list.Children.Add(With(Ramp.Text(MacText.TrySlow(_uses, _last.HooksInstalled), Ramp.Caption, _p.Text2, wrap: true), new Thickness(0, 12, 0, 0)));
        return list;
    }
}

/// <summary>Up, down when Claude answers, up again when you send: the whole product in one line. The Windows DrawIntroCurve.</summary>
public sealed class IntroCurve(Palette p) : Control
{
    public override void Render(DrawingContext g)
    {
        var r = new Rect(Bounds.Size);
        double X(double f) => r.X + f * r.Width;
        var caption = Words("Claude answers", p.Text2, strong: true);
        double top = r.Height * 0.2, low = r.Height * 0.73, bottom = r.Bottom - caption.Height - 4;
        Point[] points = [new(X(0), top), new(X(0.315), top), new(X(0.33), low), new(X(0.655), low), new(X(0.67), top), new(X(1), top)];
        g.DrawGeometry(new SolidColorBrush(p.CurveFill), null, Shape(points.Append(new Point(X(1), bottom)).Append(new Point(X(0), bottom)), close: true));
        g.DrawGeometry(null, new Pen(new SolidColorBrush(p.BrandInk), 2, lineJoin: PenLineJoin.Round), Shape(points, close: false));
        var dot = new SolidColorBrush(p.Text);
        g.DrawEllipse(dot, null, new Point(X(0.3225), (top + low) / 2), 4, 4);
        g.DrawEllipse(dot, null, new Point(X(0.6625), (top + low) / 2), 4, 4);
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
}

/// <summary>The answer being written is the shaded stretch; the music drops at its start or its end.</summary>
public sealed class WhenPicture(Palette p, bool on, bool early) : Control
{
    public override void Render(DrawingContext g)
    {
        var r = new Rect(Bounds.Size);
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
        var r = new Rect(Bounds.Size);
        double X(double f) => r.X + f * r.Width;
        double top = 8, low = r.Height * 0.62, floor = r.Height - 4;
        var ink = new SolidColorBrush(on ? p.BrandInk : p.Text3);
        var pen = new Pen(ink, 2, lineJoin: PenLineJoin.Round);
        if (pause)
        {
            g.DrawGeometry(null, pen, IntroCurve.Shape([new(X(0), top), new(X(0.4), top), new(X(0.4) + 6, floor), new(X(0.55), floor)], close: false));
            // The pause sign where the music would have gone on.
            var mid = (top + floor) / 2;
            g.FillRectangle(ink, new Rect(X(0.62) + 8, mid - 10, 5, 20), 1.5f);
            g.FillRectangle(ink, new Rect(X(0.62) + 19, mid - 10, 5, 20), 1.5f);
            return;
        }
        g.DrawGeometry(null, pen, IntroCurve.Shape([new(X(0), top), new(X(0.4), top), new(X(0.4) + 6, low), new(X(1), low)], close: false));
    }
}
