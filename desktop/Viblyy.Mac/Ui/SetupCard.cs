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
/// One answer among a few, drawn as a tile: the Windows ChoiceTile. An icon, a name, a line
/// under it, and a tick in the corner once chosen. Several can be on (a check box to
/// VoiceOver) or one of them (a radio button). A ToggleButton underneath, so the keyboard and
/// the focus ring are the system's.
///
/// In the type and the measures of a tile of Settings (<see cref="SettingTile"/>), since
/// 2026-10-11: the setup is laid out as Settings is, and its tiles are that page's tiles
/// with a tick. Without an icon the tile is a row: the name and its line, and the tick.
/// </summary>
public sealed class ChoiceTile : ToggleButton
{
    private readonly Palette _p;
    private readonly string _title;
    private readonly string _detail;
    private readonly string? _icon;
    private Border? _face;
    private Border? _mark;

    public ChoiceTile(Palette p, string title, string detail, string? icon = null, bool multi = false)
    {
        _p = p;
        _title = title;
        _detail = detail;
        _icon = icon;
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
        _mark = new Border { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var name = Ramp.Text(_title, Ramp.Body, _p.Text, strong: true);
        var detail = Ramp.Text(_detail, Ramp.Caption, _p.Text3, wrap: true);
        detail.Margin = new Thickness(0, 4, 0, 0);

        Control inside;
        if (_icon is null)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 32, 0), Children = { name, detail } };
            _mark.VerticalAlignment = VerticalAlignment.Center;
            inside = new Panel { Children = { words, _mark } };
        }
        else
        {
            var tile = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(_p.ClaudeSoft),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = Icons.Draw(_icon, _p.Claude),
            };
            name.Margin = new Thickness(0, 8, 0, 0);
            var top = new Panel { Children = { tile, _mark } };
            inside = new StackPanel { Children = { top, name, detail } };
        }
        _face = new Border { CornerRadius = new CornerRadius(8), Child = inside };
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
        if (_face is null || _mark is null) return;
        var p = _p;
        _face.Background = new SolidColorBrush(On ? Palette.Mix(p.Card, p.BrandInk, p.IsDark ? 0.10 : 0.05) : IsPointerOver ? p.CardHover : p.Card);
        _face.BorderBrush = new SolidColorBrush(On ? p.BrandInk : p.Line);
        // The chosen tile's line is a pixel thicker, and its padding a pixel less, so nothing in it moves.
        _face.BorderThickness = new Thickness(On ? 2 : 1);
        _face.Padding = new Thickness(On ? 15 : 16);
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
/// One step of the setup, named in the column on the left the way Settings names its pages
/// (<see cref="RailItem"/>): its number, its name, and under it what was answered, once it
/// has been. The step that is open carries the pill; a step that has been open carries a
/// tick and can be gone back to; a step still ahead is only named.
/// </summary>
public sealed class StepItem : Button
{
    private readonly Palette _p;
    private readonly int _number;
    private readonly string _title;
    private readonly bool _open;
    private readonly bool _seen;
    private readonly Func<(string Text, bool Ok)?> _say;
    private Border? _face;
    private TextBlock? _summary;

    public StepItem(Palette p, int number, string title, bool open, bool seen, Func<(string Text, bool Ok)?> summary)
    {
        _p = p;
        _number = number;
        _title = title;
        _open = open;
        _seen = seen;
        _say = summary;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsEnabled = seen && !open;
        Avalonia.Automation.AutomationProperties.SetName(this, title);
        Template = new FuncControlTemplate<StepItem>((item, _) => item.Build());
    }

    private Control Build()
    {
        var p = _p;
        _summary = Ramp.Text("", Ramp.Caption, p.Text3);
        var pill = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(1.5),
            Background = new SolidColorBrush(p.BrandInk),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = _open,
        };
        var ticked = _seen && !_open;
        var mark = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(16, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = ticked ? new SolidColorBrush(p.IsDark ? p.BrandInk : p.Brand) : Brushes.Transparent,
            BorderBrush = new SolidColorBrush(_open ? p.BrandInk : p.Line2),
            BorderThickness = new Thickness(ticked ? 0 : 1),
            Child = ticked
                ? new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, p.IsDark ? p.Page : p.OnBrand, 12) }
                : new TextBlock
                {
                    Text = _number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FontSize = Ramp.Caption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(_open ? p.Text : p.Text3),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
        };
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Ramp.Text(_title, Ramp.Body, _open || _seen ? p.Text : p.Text2, strong: true), _summary },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(mark);
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        _face = new Border { Height = 52, CornerRadius = new CornerRadius(6), Child = new Panel { Children = { grid, pill } } };
        Paint();
        Refresh();
        return _face;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty) Paint();
    }

    private void Paint()
    {
        if (_face is null) return;
        _face.Background = new SolidColorBrush(_open ? _p.Card : IsPointerOver && IsEnabled ? _p.CardHover : Colors.Transparent);
    }

    /// <summary>The line under the name, as things stand now. Nothing, for a step not yet opened.</summary>
    public void Refresh()
    {
        if (_summary is null) return;
        var said = _say();
        _summary.Text = said?.Text ?? "";
        _summary.Foreground = new SolidColorBrush(said?.Ok == true ? _p.Ok : _p.Text3);
        _summary.IsVisible = !string.IsNullOrEmpty(said?.Text);
    }
}

/// <summary>
/// The first start, on Now: the welcome, where Claude is used, when and how the music goes
/// down, connecting what needs it, and the music really going down once. The steps and which
/// of them are shown are <see cref="Setup"/>'s; this draws them. The Windows SetupCard, with
/// a Mac's words (MacText): its menu bar, its Accessibility permission, its players.
///
/// Every choice is saved the moment it is made, so a setup left halfway still counts, and the
/// last step is proved by the music itself rather than by a tour of Settings.
///
/// Since 2026-10-11 it is laid out across the window, as the pages it stands in for are, and
/// no longer a card 776 wide in the window's middle. The welcome is Now's two columns: the
/// words on the left, the curve on the right. Every step after it is Settings: the steps
/// named down the left, each with what was answered under it, Skip at that column's foot,
/// and the open step on the right — the question, its tiles, and Back and Next at the bottom,
/// where they stay from step to step, since the page is as tall as the window whatever it
/// shows. "When" and "What" are drawn by the picture over Settings' Music page
/// (<see cref="HowView"/>), which moves as a tile is chosen: the same line the person meets
/// again in Settings.
/// </summary>
public sealed class SetupCard : Border
{
    private readonly Palette _p;
    private readonly WindowActions _do;
    private readonly Action<SetupUses?> _finish;
    private readonly List<Action> _refresh = [];
    private readonly List<Action> _railRefresh = [];
    // The line of "When" and "What" on its way to what was chosen: thirty times a second, and
    // only while it moves.
    private readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(33) };

    private SetupStep _step = SetupStep.Welcome;
    private SetupStep _furthest = SetupStep.Welcome;
    private SetupUses _uses = SetupUses.None;
    private DateTimeOffset _tryFrom;
    private bool _claudeSeen, _tried;
    private WindowView _last;
    private HowView? _how;
    // What was chosen in this setup, until the app's state says the same a second later.
    private DuckAt? _duckAt;
    private MusicMode? _mode;

    /// <summary>How long the last step waits before it says what usually stands in the way.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(45);

    public SetupCard(Palette p, WindowView state, WindowActions actions, Action<SetupUses?> finish)
    {
        _p = p;
        _last = state;
        _do = actions;
        _finish = finish;
        MinHeight = 420;
        _motion.Tick += (_, _) =>
        {
            if (_how?.Step() != true) _motion.Stop();
        };
        DetachedFromVisualTree += (_, _) => _motion.Stop();
        ShowStep();
    }

    public SetupStep Step => _step;

    public SetupUses Uses => _uses;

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
        foreach (var piece in _railRefresh) piece();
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
        if (step > _furthest) _furthest = step;
        if (step == SetupStep.Try)
        {
            _tryFrom = _last.Now;
            _claudeSeen = _tried = false;
        }
        ShowStep();
    }

    private DuckAt CurrentDuckAt => _duckAt ?? _last.View.DuckAt;

    private MusicMode CurrentMode => _mode ?? Prefs.ReadMode();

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
        _ => tried ? MacText.DoneBody : MacText.TryLead(CurrentDuckAt, CurrentMode),
    };

    /// <summary>The step, made again: a step is changed seldom, and made whole it is simpler than one that hides pieces.</summary>
    private void ShowStep()
    {
        _refresh.Clear();
        _railRefresh.Clear();
        _how = null;
        _slowShown = ShowSlowHint;
        _playingShown = _last.Playing;
        Avalonia.Automation.AutomationProperties.SetName(this, Title(_step, _tried));
        Child = Compose(_step, _uses, _claudeSeen, _tried, _slowShown, _last.Playing, _refresh);
    }

    /// <summary>
    /// A step's controls. The welcome is two cards side by side; every other step is the
    /// column of steps and, beside it, the title at the top and the buttons at the bottom
    /// with the step's own between them, given all the room there is. What has to follow the
    /// app's state once a second is added to <paramref name="refresh"/>.
    /// </summary>
    private Control Compose(SetupStep s, SetupUses uses, bool claudeSeen, bool tried, bool slow, string? playing, List<Action> refresh)
    {
        var next = new PushButton(_p, s switch
        {
            SetupStep.Welcome => "Set up Viblyy",
            SetupStep.Try => tried ? "Done" : "Finish",
            _ => "Next",
        }, s == SetupStep.Welcome ? ButtonKind.Cover : s == SetupStep.Try && !tried ? ButtonKind.Standard : ButtonKind.Primary)
        {
            IsEnabled = s != SetupStep.Where || uses.Any,
        };
        next.Click += (_, _) => Forward();
        var skip = new PushButton(_p, s == SetupStep.Welcome ? "Skip" : "Skip setup", s == SetupStep.Welcome ? ButtonKind.Subtle : ButtonKind.Standard) { IsVisible = s != SetupStep.Try };
        skip.Click += (_, _) => _finish(s == SetupStep.Welcome ? null : _uses);

        if (s == SetupStep.Welcome)
        {
            // Now's two columns: the heading and its sentence in the card on the left, and
            // on the right an answer happening (DemoStage).
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Heading(_p, WindowText.WelcomeHeading1),
                    Heading(_p, WindowText.WelcomeHeading2, second: true),
                    With(Ramp.Text(WindowText.WelcomeBody, Ramp.Body, _p.Text2, wrap: true), new Thickness(0, 12, 0, 28)),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { next, skip } },
                },
            };
            return Cover(_p, words);
        }

        var body = Ramp.Text(Body(s, uses, tried), Ramp.Body, _p.Text2, wrap: true);
        body.Margin = new Thickness(0, 4, 0, 20);
        // The last step's sentence becomes a shorter one when the music goes down: its two
        // lines are kept, so what is under it stays where it is at that moment.
        if (s == SetupStep.Try) body.MinHeight = Ramp.Line(Ramp.Body) * 2;
        var head = new StackPanel { Children = { Ramp.Text(Title(s, tried), Ramp.Subtitle, _p.Text, strong: true), body } };

        // The steps down the left. Made again alone when the first step's ticks change which
        // steps there are, so the tile that was clicked is not made again under the pointer.
        var railSlot = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void Rail()
        {
            _railRefresh.Clear();
            railSlot.Content = StepsRail(s, tried, skip);
        }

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
                        Rail();
                    };
                content = Rows([code, desktop, browser]);
                break;

            case SetupStep.When:
                var whenDone = new ChoiceTile(_p, WindowText.WhenDone, WindowText.WhenDoneDetail) { On = CurrentDuckAt == DuckAt.WhenDone };
                var asArrives = new ChoiceTile(_p, WindowText.WhenArrives, WindowText.WhenArrivesDetail) { On = CurrentDuckAt == DuckAt.AsItArrives };
                void When(DuckAt at, ChoiceTile other)
                {
                    other.On = false;
                    _duckAt = at;
                    _do.SetDuckAt(at);
                    Drawn();
                }
                whenDone.Chosen += (_, _) => When(DuckAt.WhenDone, asArrives);
                asArrives.Chosen += (_, _) => When(DuckAt.AsItArrives, whenDone);
                content = UnderThePicture(whenDone, asArrives);
                break;

            case SetupStep.What:
                var down = new ChoiceTile(_p, WindowText.WhatDown, WindowText.WhatDownDetail(Prefs.ReadDuckLevel())) { On = CurrentMode == MusicMode.TurnDown };
                var pause = new ChoiceTile(_p, WindowText.WhatPause, WindowText.WhatPauseDetail) { On = CurrentMode == MusicMode.Pause };
                void What(MusicMode mode, ChoiceTile other)
                {
                    other.On = false;
                    _mode = mode;
                    _do.SetMode(mode);
                    Drawn();
                }
                down.Chosen += (_, _) => What(MusicMode.TurnDown, pause);
                pause.Chosen += (_, _) => What(MusicMode.Pause, down);
                content = UnderThePicture(down, pause);
                break;

            case SetupStep.Connect:
                content = ConnectTiles(uses, refresh);
                break;

            default:
                content = TryIt(uses, claudeSeen, tried, slow, playing, refresh);
                break;
        }

        var back = new PushButton(_p, "Back");
        back.Click += (_, _) => Go(Setup.Previous(_step, _uses));
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
            Children = { back, next },
        };

        var pane = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        pane.Children.Add(head);
        Grid.SetRow(content, 1);
        pane.Children.Add(content);
        Grid.SetRow(buttons, 2);
        pane.Children.Add(buttons);

        Rail();
        refresh.Add(() =>
        {
            // What the app says is what was chosen, a second later; from then on it is the app's again.
            if (_duckAt == _last.View.DuckAt) _duckAt = null;
            if (_mode == Prefs.ReadMode()) _mode = null;
        });
        var page = new Grid { ColumnDefinitions = new ColumnDefinitions("200,24,*") };
        page.Children.Add(railSlot);
        Grid.SetColumn(pane, 2);
        page.Children.Add(pane);
        return page;
    }

    /// <summary>
    /// A cover's heading is the one place the window is bold: 40, as the level on Now is, in
    /// the system's bold, as the site's heading is in its heaviest. Every other title in the
    /// window is semibold. A second line is set in Georgia's italic, a face both a Mac and
    /// Windows have, so the two read as a statement and what follows from it, and alike in
    /// both apps (Elliot's choice among four, 2026-10-11; docs/desktop.md).
    /// </summary>
    internal static TextBlock Heading(Palette p, string? text, bool second = false)
    {
        var line = Ramp.Text(text, 40, p.Text, wrap: true);
        if (second)
        {
            line.FontFamily = new FontFamily("Georgia, Times New Roman, serif");
            line.FontStyle = FontStyle.Italic;
        }
        else line.FontWeight = FontWeight.Bold;
        return line;
    }

    /// <summary>
    /// Two cards across the page in Now's proportions, for the sign-in and the welcome after
    /// it (ViblyyWindow), which have nothing of the person's own to show yet. On the left
    /// the mark and the name, the words and what to press, over the brand's colour fading
    /// out of one corner. On the right an answer happening, over and over
    /// (<see cref="DemoStage"/>).
    /// </summary>
    internal static Grid Cover(Palette p, Control words)
    {
        words.VerticalAlignment = VerticalAlignment.Center;
        var name = Ramp.Text("Viblyy", Ramp.Subtitle, p.Text, strong: true);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(12, 0, 0, 0);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { new Mark(p, 36), name } };
        var left = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Palette.Mix(p.Card, p.Brand, p.IsDark ? 0.55 : 0.10), 0),
                    new GradientStop(p.Card, 0.62),
                },
            },
            BorderBrush = new SolidColorBrush(p.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = new Panel { Margin = new Thickness(40), Children = { words, brand } },
        };
        // The card on the right is the demo's window: nothing between its edge and the picture.
        var right = new Card(p, new DemoStage(p), radius: 8, padding: 0) { ClipToBounds = true };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("59*,20,41*"), MinHeight = 420 };
        grid.Children.Add(left);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    private static T With<T>(T control, Thickness margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }

    /// <summary>
    /// Tiles in the two rows a step has room for, three to a row and four as two rows of two,
    /// as on Settings' pages. Both rows are kept whether or not the second has a tile, so a
    /// tile is the same height in every step; a row is no taller than a tile still reads as
    /// one thing at, and what a tall window has over that is left under them.
    /// </summary>
    private static Grid Rows(IReadOnlyList<Control> tiles)
    {
        var perRow = tiles.Count == 4 ? 2 : 3;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition(1000, GridUnitType.Star) { MaxHeight = 260 });
        grid.RowDefinitions.Add(new RowDefinition(12, GridUnitType.Pixel));
        grid.RowDefinitions.Add(new RowDefinition(1000, GridUnitType.Star) { MaxHeight = 260 });
        grid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        for (var r = 0; r * perRow < tiles.Count; r++)
        {
            var inRow = tiles.Skip(r * perRow).Take(perRow).ToList();
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",12,", Enumerable.Repeat("*", inRow.Count))) };
            for (var c = 0; c < inRow.Count; c++)
            {
                inRow[c].HorizontalAlignment = HorizontalAlignment.Stretch;
                inRow[c].VerticalAlignment = VerticalAlignment.Stretch;
                Grid.SetColumn(inRow[c], c * 2);
                line.Children.Add(inRow[c]);
            }
            Grid.SetRow(line, r * 2);
            grid.Children.Add(line);
        }
        return grid;
    }

    /// <summary>The line is drawn again for what is chosen now, and the column says it.</summary>
    private void Drawn()
    {
        if (_how?.Show(CurrentMode, CurrentDuckAt, Prefs.ReadDuckLevel()) == true) _motion.Start();
        foreach (var piece in _railRefresh) piece();
    }

    /// <summary>"When" and "What": Settings' picture of one answer, and under it the two answers it draws.</summary>
    private Control UnderThePicture(ChoiceTile first, ChoiceTile second)
    {
        _how = new HowView(_p) { MinHeight = 120 };
        _how.Show(CurrentMode, CurrentDuckAt, Prefs.ReadDuckLevel());
        var tiles = ViblyyWindow.TileGrid([first, second], 2, fill: false);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,12,Auto") };
        grid.Children.Add(_how);
        Grid.SetRow(tiles, 2);
        grid.Children.Add(tiles);
        return grid;
    }

    /// <summary>
    /// The steps this person walks through, down the left, and Skip at the column's foot
    /// where Settings has Quit. A step that has been open can be gone to again.
    /// </summary>
    private Control StepsRail(SetupStep open, bool tried, PushButton skip)
    {
        var items = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        var steps = Setup.Steps(_uses).Where(step => step != SetupStep.Welcome).ToList();
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var item = new StepItem(_p, i + 1, WindowText.SetupStepName(step), step == open, step <= _furthest,
                () => step <= _furthest ? Summary(step, tried) : null);
            item.Click += (_, _) =>
            {
                if (_uses.Any) Go(step);
            };
            items.Children.Add(item);
            _railRefresh.Add(item.Refresh);
        }

        (skip.Parent as Panel)?.Children.Remove(skip);
        skip.HorizontalAlignment = HorizontalAlignment.Left;
        var footer = Ramp.Text(WindowText.SetupFoot, Ramp.Caption, _p.Text3, wrap: true);
        footer.Margin = new Thickness(0, 8, 0, 0);
        var foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { skip, footer } };
        return new Grid { Children = { items, foot } };
    }

    /// <summary>What a step was answered with, for the line under its name.</summary>
    private (string Text, bool Ok) Summary(SetupStep step, bool tried)
    {
        switch (step)
        {
            case SetupStep.Where:
                return (WindowText.WhereSummary(_uses), false);
            case SetupStep.When:
                return (CurrentDuckAt == DuckAt.AsItArrives ? WindowText.WhenArrives : WindowText.WhenDone, false);
            case SetupStep.What:
                return (WindowText.WhatSummary(CurrentMode, Prefs.ReadDuckLevel()), false);
            case SetupStep.Connect:
                var missing = (_uses.Code && !_last.HooksInstalled ? 1 : 0) + (_uses.Desktop && !_last.DesktopAllowed ? 1 : 0) + (_uses.Browser && !_last.BrowserLinked ? 1 : 0);
                return (WindowText.ConnectionsSummary(missing), missing == 0);
            default:
                return (WindowText.TrySummary(tried), tried);
        }
    }

    /// <summary>
    /// The Connect step, in the tiles of Settings' Connections page: what was picked, each
    /// with its state in the corner, and Open at login for everyone.
    /// </summary>
    private Control ConnectTiles(SetupUses uses, List<Action> refresh)
    {
        var tiles = new List<Control>();
        void Tile(SettingTile tile)
        {
            tiles.Add(tile);
            refresh.Add(tile.Refresh);
        }
        if (uses.Code)
        {
            var connect = new PushButton(_p, "Connect", ButtonKind.Primary);
            connect.Click += (_, _) => { if (!_last.HooksInstalled) _do.ConnectHooks(); };
            Tile(new SettingTile(_p, Icons.Terminal, WindowText.ClaudeCode, () => (WindowText.HooksSignal(_last.HooksInstalled, _last.LastHook, _last.Now), false), connect,
                () => (WindowText.Connected(_last.HooksInstalled), _last.HooksInstalled), claude: true));
            refresh.Add(() => connect.IsVisible = !_last.HooksInstalled);
        }
        if (uses.Desktop)
        {
            var allow = new PushButton(_p, "Allow…", ButtonKind.Primary);
            allow.Click += (_, _) => _do.AllowDesktop();
            Tile(new SettingTile(_p, Icons.Chat, WindowText.ClaudeDesktop, () => (MacText.DesktopSetup(_last.DesktopAllowed, _last.ClaudeLocale).Hint, false), allow,
                () => _last.DesktopAllowed ? (WindowText.DesktopFollowed, true) : null, claude: true));
            refresh.Add(() => allow.IsVisible = !_last.DesktopAllowed);
        }
        if (uses.Browser)
        {
            // Not linked may be an extension not installed: the button is the way to it.
            var get = new PushButton(_p, WindowText.GetExtension);
            get.Click += (_, _) => _do.OpenExtension();
            Tile(new SettingTile(_p, Icons.Globe, WindowText.BrowserMusic, () => (WindowText.BrowserHint(_last.BrowserLinked, _last.BrowserOff), false), get,
                () => (WindowText.BrowserStatus(_last.BrowserLinked, _last.BrowserOff), _last.BrowserLinked), claude: true));
            refresh.Add(() => get.IsVisible = !_last.BrowserLinked && !_last.BrowserOff);
        }
        var login = new Toggle(_p, "Open at login", _last.OpenAtLogin);
        login.IsCheckedChanged += (_, _) => _do.SetOpenAtLogin(login.On);
        Tile(new SettingTile(_p, Icons.Power, "Open at login", () => (MacText.LoginHint, false), login));
        foreach (var piece in refresh) piece();
        return Rows(tiles);
    }

    // The last step. What Viblyy has seen is the picture: one line that names what is still
    // missing, over the welcome's curve, lit as far as things have come. What the person does
    // is the two tiles under it, numbered, which nothing in them invites a click on (they
    // were once rings that ticked themselves, and read as boxes to tick: Windows, 2026-10-08).
    // A number becomes a tick once Viblyy knows it was done: the music as soon as Spotify or
    // Apple Music says it is playing, by its name and before any message; the message when
    // Claude is seen. The music's tick is the moment's, and goes again if the music stops
    // before the answer: then there is nothing to turn down.
    private Control TryIt(SetupUses uses, bool claudeSeen, bool tried, bool slow, string? playing, List<Action> refresh)
    {
        var p = _p;
        var done = new[] { tried || playing is not null, claudeSeen || tried };
        (string Name, string Detail)[] items =
        [
            (WindowText.TryPlay, MacText.TryPlayDetail(tried ? null : playing)),
            (WindowText.TrySend, WindowText.TrySendDetail(uses)),
        ];
        var tiles = new List<Control>();
        for (var i = 0; i < items.Length; i++)
        {
            var disc = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                VerticalAlignment = VerticalAlignment.Center,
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
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Ramp.Text(items[i].Name, Ramp.Body, p.Text, strong: true),
                    With(Ramp.Text(items[i].Detail, Ramp.Caption, p.Text3, wrap: true), new Thickness(0, 4, 0, 0)),
                },
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Children.Add(disc);
            Grid.SetColumn(words, 1);
            row.Children.Add(words);
            tiles.Add(new Card(p, row, radius: 8, padding: 16));
        }

        // The line names what is still missing: the music first, then the message. With the
        // extension linked the music may be a tab's, which nothing says before an answer, so
        // the music is then not called missing.
        var mode = CurrentMode;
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
        var said = Ramp.Text(text, Ramp.Body, reached ? p.Text : p.Text2, strong: reached);
        said.VerticalAlignment = VerticalAlignment.Center;
        said.Margin = new Thickness(8, 0, 0, 0);
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        status.Children.Add(sign);
        Grid.SetColumn(said, 1);
        status.Children.Add(said);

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
        var picture = new Card(p, shown, radius: 8, padding: 16);

        var under = ViblyyWindow.TileGrid(tiles, 2, fill: false);
        // The hint, once it is due, in a line under both.
        var hint = With(Ramp.Text(MacText.TrySlow(uses, _last.HooksInstalled), Ramp.Caption, p.Text2, wrap: true), new Thickness(0, 12, 0, 0));
        hint.IsVisible = slow;
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,12,Auto,Auto") };
        grid.Children.Add(picture);
        Grid.SetRow(under, 2);
        grid.Children.Add(under);
        Grid.SetRow(hint, 3);
        grid.Children.Add(hint);
        return grid;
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
}
