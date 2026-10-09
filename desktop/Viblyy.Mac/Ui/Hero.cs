using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Viblyy.Mac.Ui;

/// <summary>
/// The left half of the Now page, one card from top to bottom: what is playing; how loud it
/// is; whether the music is down and for whom; its level over the last fifteen minutes; and
/// today's three numbers as its foot. The Windows HeroCard (Viblyy/Ui/Hero.cs).
///
/// The card moves with the music: a duck and a restore are fades, so the level, the dot at
/// the end of the curve and their colour take the same eight tenths of a second, green
/// while the music plays and lavender while it is down. The window's own clock steps it
/// (<see cref="Step"/>); the card keeps none.
///
/// A Mac's players give their title and artist to a script but no picture, so the box where
/// Windows draws the cover holds the player's own icon here, and bars that move while the
/// player says it is playing.
/// </summary>
public sealed class HeroCard : Border
{
    private const double FadeMs = 800;

    private readonly Palette _p;
    private readonly Border _artIcon;
    private readonly Bars _bars;
    private readonly TextBlock _title, _artist, _source, _level, _suffix, _heading, _since, _why;
    private readonly PushButton _back;
    private readonly HeroCurve _curve;
    private readonly StatText _answers, _quiet, _streak;
    private Bitmap? _shownIcon;
    private bool _iconDrawn;

    // 0 while the music is up and 1 while it is down, and on its way between them during a fade.
    private double _down, _from, _to;
    private long _fadeStart;
    private bool _fading, _shown, _ducked, _beats;
    private MusicMode _mode;
    private int _duckLevel = Prefs.DefaultDuckLevel;

    public HeroCard(Palette p, Action bringBack)
    {
        _p = p;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Avalonia.Automation.AutomationProperties.SetName(this, "Music");

        // The box the cover would stand in: the player's icon, and the bars at its foot.
        _artIcon = new Border { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
        _bars = new Bars(p) { Height = 16, Margin = new Thickness(10, 0, 10, 8), VerticalAlignment = VerticalAlignment.Bottom };
        var art = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = new SolidColorBrush(Palette.Mix(p.BrandEdge, p.Claude, 0.3)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Panel { Children = { _artIcon, _bars } },
        };

        _title = Ramp.Text("", Ramp.Subtitle, p.Text, strong: true);
        _artist = Ramp.Text("", Ramp.Body, p.Text2);
        _source = Ramp.Text("", Ramp.Caption, p.Text3);
        _source.Margin = new Thickness(0, 4, 0, 0);
        var track = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0), Children = { _title, _artist, _source } };

        _level = Ramp.Text("", 40, p.BrandInk, strong: true);
        _level.HorizontalAlignment = HorizontalAlignment.Right;
        _suffix = Ramp.Text("", Ramp.Caption, p.Text3);
        _suffix.HorizontalAlignment = HorizontalAlignment.Right;
        var loud = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { _level, _suffix } };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(24, 24, 24, 0) };
        top.Children.Add(art);
        Grid.SetColumn(track, 1);
        top.Children.Add(track);
        Grid.SetColumn(loud, 2);
        top.Children.Add(loud);

        _heading = Ramp.Text("", Ramp.Subtitle, p.Text, strong: true);
        _since = Ramp.Text("", Ramp.Caption, p.Text3);
        _since.VerticalAlignment = VerticalAlignment.Bottom;
        _since.Margin = new Thickness(8, 0, 0, 4);
        _why = new TextBlock { FontSize = Ramp.Body, LineHeight = Ramp.Line(Ramp.Body), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { _heading, _since } }, _why },
        };
        _back = new PushButton(p, "Music back up now", ButtonKind.Primary) { Margin = new Thickness(16, 0, 0, 0) };
        _back.Click += (_, _) => bringBack();
        var mid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(24, 20, 24, 0) };
        mid.Children.Add(words);
        Grid.SetColumn(_back, 1);
        mid.Children.Add(_back);

        _curve = new HeroCurve(p) { Margin = new Thickness(24, 12, 24, 0), MinHeight = 120 };

        var ago = Ramp.Text("15 min ago", Ramp.Caption, p.Text3);
        var now = Ramp.Text("now", Ramp.Caption, p.Text3);
        now.HorizontalAlignment = HorizontalAlignment.Right;
        var axis = new Grid { Margin = new Thickness(24, 8, 24, 12), Children = { ago, now } };

        // Wispr Flow's three numbers, for what Viblyy gives: answers, quiet, days in a row.
        _answers = new StatText(p, ruled: false);
        _quiet = new StatText(p, ruled: true);
        _streak = new StatText(p, ruled: true);
        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        stats.Children.Add(_answers);
        Grid.SetColumn(_quiet, 1);
        stats.Children.Add(_quiet);
        Grid.SetColumn(_streak, 2);
        stats.Children.Add(_streak);
        var foot = new Border { BorderBrush = new SolidColorBrush(p.Line), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 16), Child = stats };

        var rows = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        rows.Children.Add(top);
        Grid.SetRow(mid, 1);
        rows.Children.Add(mid);
        Grid.SetRow(_curve, 2);
        rows.Children.Add(_curve);
        Grid.SetRow(axis, 3);
        rows.Children.Add(axis);
        Grid.SetRow(foot, 4);
        rows.Children.Add(foot);
        Child = rows;
    }

    /// <summary>The app's latest state, once a second. True while something on the card is moving.</summary>
    public bool Show(WindowView s)
    {
        var d = s.Data;
        var v = s.View;
        var paused = v.IsPaused(s.Now);
        _mode = Prefs.ReadMode();
        _duckLevel = Prefs.ReadDuckLevel();
        _ducked = v.Ducked;

        var to = v.Ducked ? 1.0 : 0.0;
        if (!_shown)
        {
            // The first look: where the music is, not a fade towards it.
            _shown = true;
            _down = _to = to;
        }
        else if (to != _to)
        {
            _from = _down;
            _to = to;
            _fadeStart = Environment.TickCount64;
            _fading = true;
        }

        // What is playing: the track when the player names one, then the player itself.
        var player = d.Player;
        if (player is { Title: { } named } && named.Trim().Length > 0)
        {
            _title.Text = named;
            _artist.Text = player.Artist ?? "";
            _source.Text = player.Name;
        }
        else
        {
            _title.Text = player?.Name ?? s.Playing ?? WindowText.NoMusic;
            _artist.Text = "";
            _source.Text = "";
        }
        _artist.IsVisible = _artist.Text.Length > 0;
        _source.IsVisible = _source.Text.Length > 0;
        ShowIcon(player?.Icon);

        _heading.Text = WindowText.Title(v, s.Now);
        _since.Text = !paused && v.Ducked && v.DuckedSince is { } at ? WindowText.Since(s.Now - at) : "";
        var why = WindowText.WhyShort(v, s.Now);
        Ramp.Sentence(_why, why.Bold, why.Rest, _p);
        _why.IsVisible = why.Bold is not null || why.Rest.Length > 0;
        _back.IsVisible = v.Ducked && !paused && !d.NothingYet;

        _answers.Show(WindowText.AnswersToday(d.Today.Answers));
        _quiet.Show(WindowText.QuietToday(d.Today.Quiet));
        _streak.Show(WindowText.Streak(d.Streak));

        _curve.Dips = d.Dips;
        _curve.Now = s.Now;
        _beats = player?.Playing == true && !paused;
        Paint();
        return _fading || _beats;
    }

    /// <summary>One step of the fade and of the bars. False when nothing is moving any more.</summary>
    public bool Step()
    {
        if (_fading)
        {
            var part = Math.Clamp((Environment.TickCount64 - _fadeStart) / FadeMs, 0, 1);
            _down = _from + (_to - _from) * (1 - Math.Pow(1 - part, 3));
            if (part >= 1) _fading = false;
            Paint();
        }
        else if (_beats) _bars.InvalidateVisual();
        return _fading || _beats;
    }

    /// <summary>The level, its colour, the curve's dot and the bars, at where the fade is now.</summary>
    private void Paint()
    {
        // Green while the music plays, lavender while it is down.
        var ink = Palette.Mix(_p.Ok, _p.BrandInk, _down);
        var target = _mode == MusicMode.Pause ? 0 : _duckLevel;
        var loudness = 1 - _down * (1 - target / 100.0);
        _level.Text = _ducked && _mode == MusicMode.Pause && !_fading
            ? WindowText.Level(true, _mode, _duckLevel)
            : WindowText.Percent((int)Math.Round(loudness * 100));
        _level.Foreground = new SolidColorBrush(ink);
        _suffix.Text = WindowText.LevelSuffix(_ducked, _mode);
        _suffix.IsVisible = _suffix.Text.Length > 0;

        _curve.Down = _down;
        _curve.Fading = _fading;
        _curve.Ink = ink;
        _curve.InvalidateVisual();
        _bars.Loudness = loudness;
        _bars.Beating = _beats;
        _bars.InvalidateVisual();
    }

    private void ShowIcon(Bitmap? icon)
    {
        if (_iconDrawn && _shownIcon == icon) return;
        _iconDrawn = true;
        _shownIcon = icon;
        if (icon is not null) _artIcon.Child = new Image { Source = icon, Width = 28, Height = 28, Stretch = Stretch.Uniform };
        else _artIcon.Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Music, _p.OnBrand, 20) };
    }
}

/// <summary>
/// One of the three numbers at the card's foot: the number, its unit small beside it, and
/// what it counts under it. The Windows StatTile without a card of its own.
/// </summary>
public sealed class StatText : Border
{
    private readonly TextBlock _value;
    private readonly TextBlock _unit;
    private readonly TextBlock _label;

    public StatText(Palette p, bool ruled)
    {
        // A line between one number and the next.
        if (ruled)
        {
            BorderBrush = new SolidColorBrush(p.Line);
            BorderThickness = new Thickness(1, 0, 0, 0);
            Padding = new Thickness(16, 0, 0, 0);
        }
        _value = Ramp.Text("", Ramp.Subtitle, p.Text, strong: true);
        _unit = Ramp.Text("", Ramp.Body, p.Text2);
        // On the number's baseline.
        _unit.VerticalAlignment = VerticalAlignment.Bottom;
        _unit.Margin = new Thickness(4, 0, 0, 3);
        _label = Ramp.Text("", Ramp.Caption, p.Text2);
        Child = new StackPanel
        {
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { _value, _unit } }, _label },
        };
    }

    public void Show(WindowText.Stat stat)
    {
        _value.Text = stat.Value;
        _unit.Text = stat.Unit;
        _unit.IsVisible = stat.Unit.Length > 0;
        _label.Text = stat.Label;
        Avalonia.Automation.AutomationProperties.SetName(this, $"{stat.Value} {stat.Unit} {stat.Label}".Replace("  ", " "));
    }
}

/// <summary>
/// The level of the music over the last fifteen minutes, as tall as the card has room for.
/// Each dip is an answer, named after the session that gave it; the dot is now, and during a
/// fade it is on its way. The Windows HeroCard's curve, drawn the same way.
/// </summary>
public sealed class HeroCurve : Control
{
    private readonly Palette _p;

    public HeroCurve(Palette p)
    {
        _p = p;
        Avalonia.Automation.AutomationProperties.SetName(this, "The music's level over the last 15 minutes");
    }

    public IReadOnlyList<Dip> Dips { get; set; } = [];
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;

    /// <summary>0 while the music is up, 1 while it is down, between them during a fade.</summary>
    public double Down { get; set; }
    public bool Fading { get; set; }
    public Color Ink { get; set; }

    public override void Render(DrawingContext g)
    {
        var p = _p;
        double width = Bounds.Width, height = Bounds.Height;
        if (width < 40 || height < 60) return;
        double yFull = 8, yLow = height - 30, yBottom = height, right = width - 8;

        var grid = new Pen(new SolidColorBrush(p.Grid), 1, new DashStyle([2, 4], 0));
        g.DrawLine(grid, new Point(0, yFull), new Point(width, yFull));
        g.DrawLine(grid, new Point(0, yLow), new Point(width, yLow));

        var from = Now - LevelHistory.Window;
        var span = LevelHistory.Window.TotalSeconds;
        const double ramp = 6;
        double X(DateTimeOffset t) => Math.Clamp((t - from).TotalSeconds / span, 0, 1) * right;

        // From `tail` on, the points stand at the level the music is on its way to.
        var points = new List<Point> { new(0, yFull) };
        var tail = -1;
        foreach (var d in Dips)
        {
            var x0 = X(d.Start);
            var x1 = d.End is { } end ? X(end) : X(Now);
            // A dip narrower than its two ramps would draw a line that crosses itself.
            var r = Math.Min(ramp, Math.Max(0, (x1 - x0) / 2));
            if (d.Start > from) { points.Add(new Point(x0, yFull)); points.Add(new Point(x0 + r, yLow)); }
            else points[^1] = new Point(0, yLow);
            if (d.End is not null)
            {
                points.Add(new Point(x1 - r, yLow));
                points.Add(new Point(x1, yFull));
                tail = points.Count - 1;
            }
            else
            {
                tail = points.Count - 1;
                points.Add(new Point(x1, yLow));
            }
        }
        var nowX = X(Now);
        if (points[^1].X < nowX) points.Add(new Point(nowX, points[^1].Y));

        var dotY = yFull + (yLow - yFull) * Down;
        if (Fading && tail >= 0)
            for (var i = tail; i < points.Count; i++) points[i] = new Point(points[i].X, dotY);
        else dotY = points[^1].Y;

        var under = points.Append(new Point(points[^1].X, yBottom)).Append(new Point(0, yBottom));
        g.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(p.IsDark ? 46 : 30), Ink.R, Ink.G, Ink.B)), null, IntroCurve.Shape(under, close: true));
        g.DrawGeometry(null, new Pen(new SolidColorBrush(Ink), 2, lineJoin: PenLineJoin.Round), IntroCurve.Shape(points, close: false));
        g.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, Ink.R, Ink.G, Ink.B)), null, new Point(nowX, dotY), 8, 8);
        g.DrawEllipse(new SolidColorBrush(p.Text), null, new Point(nowX, dotY), 4, 4);

        // Each dip is named after who answered, centred under it. A name may be wider than its
        // dip; it is left out only where it would run into the name before it or off the plot.
        double free = 0;
        foreach (var d in Dips)
        {
            var x0 = Math.Max(X(d.Start), 0);
            var x1 = d.End is { } end ? X(end) : X(Now);
            var name = IntroCurve.Words(d.Who, p.Text2, strong: true);
            var left = Math.Min((x0 + x1) / 2 - name.Width / 2, width - name.Width);
            if (left < free) continue;
            g.DrawText(name, new Point(left, yLow + 8));
            free = left + name.Width + 12;
        }
    }
}

/// <summary>
/// Four bars at the foot of the player's box, as tall as the music is loud. They move only
/// while the player says it is playing, and stand still and unseen otherwise.
/// </summary>
public sealed class Bars : Control
{
    private readonly Palette _p;

    public Bars(Palette p) => _p = p;

    /// <summary>How loud the music is now, 0 to 1.</summary>
    public double Loudness { get; set; } = 1;
    public bool Beating { get; set; }

    public override void Render(DrawingContext g)
    {
        if (!Beating) return;
        double width = Bounds.Width, height = Bounds.Height;
        if (width < 8 || height < 4) return;
        const double gap = 3;
        var w = (width - gap * 3) / 4;
        var t = Environment.TickCount64 / 1000.0;
        var brush = new SolidColorBrush(_p.OnBrand);
        for (var i = 0; i < 4; i++)
        {
            var beat = 0.5 + 0.5 * Math.Sin(t * (5.1 + i * 1.7) + i * 2.1);
            var h = height * (0.2 + 0.8 * beat) * (0.3 + 0.7 * Loudness);
            g.DrawRectangle(brush, null, new Rect(i * (w + gap), height - h, w, h));
        }
    }
}
