using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Viblyy.Mac.Ui;

/// <summary>
/// What was turned down: a name to show and the app's own icon, or a tab's favicon, when
/// there is one; otherwise the music note. <see cref="Side"/> says who named it (<see cref="NowPlaying"/>).
/// The Windows PlayerInfo.
/// </summary>
public sealed record PlayerInfo(string Name, Bitmap? Icon, NowPlaying.Side Side = NowPlaying.Side.Programs);

/// <summary>The program that plays and how loud it is now, with the program's own icon. The Windows PlayerCard.</summary>
public sealed class PlayerCard : Border
{
    private readonly Palette _p;
    private readonly Border _icon;
    private readonly TextBlock _name;
    private readonly TextBlock _level;
    private readonly TextBlock _suffix;
    private Bitmap? _shownIcon;

    public PlayerCard(Palette p)
    {
        _p = p;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Height = 64;
        Padding = new Thickness(12, 0, 16, 0);
        VerticalAlignment = VerticalAlignment.Center;
        _icon = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ClipToBounds = true };
        _name = Ramp.Text("", Ramp.Caption, p.Text3);
        _level = Ramp.Text("", Ramp.Subtitle, p.Text, strong: true);
        _suffix = Ramp.Text("", Ramp.Caption, p.Text3);
        _suffix.VerticalAlignment = VerticalAlignment.Bottom;
        _suffix.Margin = new Thickness(4, 0, 0, 4);
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                _icon,
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { _name, new StackPanel { Orientation = Orientation.Horizontal, Children = { _level, _suffix } } },
                },
            },
        };
    }

    public void Show(PlayerInfo player, bool ducked)
    {
        _name.Text = player.Name;
        _level.Text = WindowText.Level(ducked);
        _suffix.Text = WindowText.LevelSuffix(ducked);
        _suffix.IsVisible = _suffix.Text.Length > 0;
        Avalonia.Automation.AutomationProperties.SetName(this, _suffix.IsVisible ? $"{player.Name}, {_level.Text} {_suffix.Text}" : $"{player.Name}, {_level.Text}");
        if (_shownIcon == player.Icon && _icon.Child is not null) return;
        _shownIcon = player.Icon;
        if (player.Icon is { } image)
        {
            _icon.Background = null;
            _icon.Child = new Image { Source = image, Width = 32, Height = 32, Stretch = Stretch.Uniform };
        }
        else
        {
            _icon.Background = new SolidColorBrush(_p.CardHover);
            _icon.Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Music, _p.Text2) };
        }
    }
}

/// <summary>
/// One number on the Now page, large, with its unit small beside it and what it counts under
/// it: Wispr Flow's "26.4K total words", for answers, quiet and days in a row. The Windows StatTile.
/// </summary>
public sealed class StatTile : Border
{
    private readonly TextBlock _value;
    private readonly TextBlock _unit;
    private readonly TextBlock _label;

    public StatTile(Palette p)
    {
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(20, 14, 12, 16);
        _value = Ramp.Text("", Ramp.Title, p.Text, strong: true);
        _unit = Ramp.Text("", Ramp.Body, p.Text2);
        // On the number's baseline, as the header sets "for 38 s" beside its title.
        _unit.VerticalAlignment = VerticalAlignment.Bottom;
        _unit.Margin = new Thickness(4, 0, 0, 6);
        _label = Ramp.Text("", Ramp.Caption, p.Text2);
        _label.Margin = new Thickness(0, 2, 0, 0);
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
/// The level of the music over the last fifteen minutes. Each dip is an answer, named after
/// the session that gave it; the dot is now. The Windows CurveView, drawn the same way.
/// </summary>
public sealed class CurveView : Control
{
    private const double Plot = 150;
    private readonly Palette _p;

    public CurveView(Palette p)
    {
        _p = p;
        Height = 16 + Plot + 8 + Ramp.Line(Ramp.Caption) + 12;
        Avalonia.Automation.AutomationProperties.SetName(this, "The music's level over the last 15 minutes");
    }

    public IReadOnlyList<Dip> Dips { get; set; } = [];
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;
    public bool Ducked { get; set; }

    private static FormattedText Words(string text, Color ink, bool strong = false) => new(
        text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily.Default, FontStyle.Normal, strong ? FontWeight.SemiBold : FontWeight.Normal),
        Ramp.Caption, new SolidColorBrush(ink));

    public override void Render(DrawingContext g)
    {
        var p = _p;
        var width = Bounds.Width;
        g.DrawRectangle(new SolidColorBrush(p.Card), new Pen(new SolidColorBrush(p.Line)), new Rect(0.5, 0.5, width - 1, Bounds.Height - 1), 8, 8);

        const double axisW = 40;
        var plot = new Rect(16 + axisW, 16, Math.Max(0, width - 32 - axisW), Plot);
        double yFull = plot.Y + 20, yLow = plot.Y + 118, yBottom = plot.Bottom;

        var grid = new Pen(new SolidColorBrush(p.Grid), 1, new DashStyle([2, 4], 0));
        g.DrawLine(grid, new Point(plot.X, yFull), new Point(width - 16, yFull));
        g.DrawLine(grid, new Point(plot.X, yLow), new Point(width - 16, yLow));
        var full = Words("100 %", p.Text3);
        g.DrawText(full, new Point(16, yFull - full.Height / 2));
        var low = Words(WindowText.Level(true), p.Text3);
        g.DrawText(low, new Point(16, yLow - low.Height / 2));

        var from = Now - LevelHistory.Window;
        var span = LevelHistory.Window.TotalSeconds;
        const double ramp = 6;
        double X(DateTimeOffset t) => plot.X + Math.Clamp((t - from).TotalSeconds / span, 0, 1) * (plot.Width - 8);

        var points = new List<Point> { new(plot.X, yFull) };
        foreach (var d in Dips)
        {
            var x0 = X(d.Start);
            var x1 = d.End is { } end ? X(end) : X(Now);
            // A dip narrower than its two ramps would draw a line that crosses itself.
            var r = Math.Min(ramp, Math.Max(0, (x1 - x0) / 2));
            if (d.Start > from) { points.Add(new Point(x0, yFull)); points.Add(new Point(x0 + r, yLow)); }
            else points[^1] = new Point(plot.X, yLow);
            if (d.End is not null) { points.Add(new Point(x1 - r, yLow)); points.Add(new Point(x1, yFull)); }
            else points.Add(new Point(x1, yLow));
        }
        var nowX = X(Now);
        if (points[^1].X < nowX) points.Add(new Point(nowX, points[^1].Y));

        var fill = new StreamGeometry();
        using (var c = fill.Open())
        {
            c.BeginFigure(points[0], true);
            foreach (var pt in points.Skip(1)) c.LineTo(pt);
            c.LineTo(new Point(points[^1].X, yBottom));
            c.LineTo(new Point(plot.X, yBottom));
            c.EndFigure(true);
        }
        g.DrawGeometry(new SolidColorBrush(p.CurveFill), null, fill);
        var line = new StreamGeometry();
        using (var c = line.Open())
        {
            c.BeginFigure(points[0], false);
            foreach (var pt in points.Skip(1)) c.LineTo(pt);
            c.EndFigure(false);
        }
        g.DrawGeometry(null, new Pen(new SolidColorBrush(Dips.Count == 0 ? p.Ok : p.BrandInk), 2, lineJoin: PenLineJoin.Round), line);
        g.DrawEllipse(new SolidColorBrush(p.Text), null, new Point(nowX, points[^1].Y), 4, 4);

        // Each dip is named after who answered, centred under it. A name may be wider than its
        // dip; it is left out only where it would run into the name before it or off the plot.
        var free = plot.X;
        foreach (var d in Dips)
        {
            var x0 = Math.Max(X(d.Start), plot.X);
            var x1 = d.End is { } end ? X(end) : X(Now);
            var name = Words(d.Who, p.Text2, strong: true);
            var left = Math.Min((x0 + x1) / 2 - name.Width / 2, width - 16 - name.Width);
            if (left < free) continue;
            g.DrawText(name, new Point(left, yLow + 8));
            free = left + name.Width + 12;
        }

        var axisY = plot.Bottom + 8;
        g.DrawText(Words("15 min ago", p.Text3), new Point(plot.X, axisY));
        var now = Words("now", p.Text3);
        g.DrawText(now, new Point(width - 16 - now.Width, axisY));
    }
}

/// <summary>
/// The one next step, at the top of the Now page: what it is, a sentence, the button that
/// does it, and a cross that closes it for good (<see cref="Tips"/>). The Windows TipCard.
/// </summary>
public sealed class TipCard : Border
{
    private readonly Palette _p;
    private readonly TextBlock _words;
    private readonly PushButton _action;

    public TipCard(Palette p, Action<Tip> act, Action<Tip> close)
    {
        _p = p;
        Background = new SolidColorBrush(p.InfoBack);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(16, 12, 12, 12);
        MinHeight = 56;
        var icon = Icons.Draw(Icons.Info, p.InfoInk, 20);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        _words = new TextBlock { FontSize = Ramp.Body, LineHeight = Ramp.Line(Ramp.Body), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _action = new PushButton(p, "", ButtonKind.Primary) { Margin = new Thickness(16, 0, 8, 0) };
        _action.Click += (_, _) => { if (Tip is { } t) act(t); };
        var cross = new PushButton(p, "", ButtonKind.Subtle, Icons.Close);
        Avalonia.Automation.AutomationProperties.SetName(cross, "Close this suggestion");
        cross.Click += (_, _) => { if (Tip is { } t) close(t); };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        grid.Children.Add(icon);
        Grid.SetColumn(_words, 1);
        grid.Children.Add(_words);
        Grid.SetColumn(_action, 2);
        grid.Children.Add(_action);
        Grid.SetColumn(cross, 3);
        grid.Children.Add(cross);
        Child = grid;
    }

    public Tip? Tip { get; private set; }

    public void Show(Tip tip)
    {
        if (Tip == tip) return;
        Tip = tip;
        Ramp.Sentence(_words, WindowText.TipTitle(tip) + " ", WindowText.TipBody(tip), _p);
        foreach (var run in _words.Inlines!.OfType<Avalonia.Controls.Documents.Run>()) run.Foreground = new SolidColorBrush(_p.Text);
        _action.Text = WindowText.TipAction(tip);
        Avalonia.Automation.AutomationProperties.SetName(this, $"{WindowText.TipTitle(tip)} {WindowText.TipBody(tip)}");
    }
}

/// <summary>One answer on today's list: when, who, and how long the music stayed down. The Windows DipRow.</summary>
public sealed class DipRow : Border
{
    public DipRow(Palette p, string at, string who, string length, bool now)
    {
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Height = 44;
        Padding = new Thickness(16, 0);
        Avalonia.Automation.AutomationProperties.SetName(this, $"{at}, {who}, {length}");
        var time = Ramp.Text(at, Ramp.Body, p.Text3);
        time.MinWidth = 40;
        time.Margin = new Thickness(0, 0, 16, 0);
        time.VerticalAlignment = VerticalAlignment.Center;
        var name = Ramp.Text(who, Ramp.Body, p.Text, strong: true);
        name.VerticalAlignment = VerticalAlignment.Center;
        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        if (now) end.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(p.BrandInk), VerticalAlignment = VerticalAlignment.Center });
        end.Children.Add(Ramp.Text(length, Ramp.Body, now ? p.Text : p.Text2, strong: now));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        grid.Children.Add(time);
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        Grid.SetColumn(end, 2);
        grid.Children.Add(end);
        Child = grid;
    }
}
