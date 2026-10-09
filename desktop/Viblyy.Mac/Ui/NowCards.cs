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
public sealed record PlayerInfo(string Name, Bitmap? Icon, NowPlaying.Side Side = NowPlaying.Side.Programs)
{
    /// <summary>The player behind it, for asking again what it plays. Null for the tabs: they are the extension's to name.</summary>
    public Player? Source { get; init; }

    /// <summary>What the player says it is playing (<see cref="OsascriptPlayers.TrackAsync"/>), when it says.</summary>
    public string? Title { get; init; }
    public string? Artist { get; init; }

    /// <summary>The player said "playing" when it was last asked: the bars on its box move.</summary>
    public bool Playing { get; init; }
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

/// <summary>
/// One answer on today's list: when, who, and how long the music stayed down. A row in the
/// Today card, with a line over every row but the first. The Windows TodayCard's rows.
/// </summary>
public sealed class DipRow : Border
{
    /// <summary>A row's height, which the window counts with when it says how many fit.</summary>
    public const double Tall = 40;

    public DipRow(Palette p, string at, string who, string length, bool now, bool ruled)
    {
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(0, ruled ? 1 : 0, 0, 0);
        Height = Tall;
        Margin = new Thickness(16, 0);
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
