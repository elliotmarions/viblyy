using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Viblyy.Mac.Ui;

/// <summary>
/// One page of Settings, named in the column on the left: an icon, the page's name, and a
/// line under it that says how the page stands, so most questions are answered without
/// opening it. A short pill at the row's left edge marks the page that is open. The Windows
/// RailItem. A Button underneath, so the keyboard and VoiceOver are the system's.
/// </summary>
public sealed class RailItem : Button
{
    private readonly Palette _p;
    private readonly string _icon;
    private readonly string _title;
    private readonly bool _selected;
    private readonly Func<(string Text, bool Ok)> _say;
    private Border? _face;
    private TextBlock? _summary;

    public RailItem(Palette p, string icon, string title, bool selected, Func<(string Text, bool Ok)> summary)
    {
        _p = p;
        _icon = icon;
        _title = title;
        _selected = selected;
        _say = summary;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Avalonia.Automation.AutomationProperties.SetName(this, title);
        Template = new FuncControlTemplate<RailItem>((item, _) => item.Build());
    }

    private Control Build()
    {
        _summary = Ramp.Text("", Ramp.Caption, _p.Text3);
        var pill = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(1.5),
            Background = new SolidColorBrush(_p.BrandInk),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = _selected,
        };
        var glyph = Icons.Draw(_icon, _selected ? _p.Text : _p.Text2);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        glyph.Margin = new Thickness(16, 0, 12, 0);
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Ramp.Text(_title, Ramp.Body, _p.Text, strong: true), _summary },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(glyph);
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
        _face.Background = new SolidColorBrush(_selected ? _p.Card : IsPointerOver ? _p.CardHover : Colors.Transparent);
    }

    /// <summary>The line under the name, as things stand now.</summary>
    public void Refresh()
    {
        if (_summary is null) return;
        var (text, ok) = _say();
        _summary.Text = text;
        _summary.Foreground = new SolidColorBrush(ok ? _p.Ok : _p.Text3);
    }
}

/// <summary>
/// One setting as a tile: an icon, what it is, a sentence under it that may wrap, and the
/// control that changes it at the tile's foot. The tiles of a page share its width and its
/// height, the way the setup's tiles do. The Windows SettingTile.
///
/// A connection's tile carries Claude's colours on its icon and its state in the corner, in
/// a word and a dot, like a session's row. A switch sits in that corner instead: it is its
/// own state.
/// </summary>
public sealed class SettingTile : Border
{
    private readonly Palette _p;
    private readonly TextBlock _hint;
    private readonly TextBlock _stateText;
    private readonly Ellipse _stateDot;
    private readonly StackPanel _stateRow;
    private readonly Func<(string Text, bool Ok)> _say;
    private readonly Func<(string Text, bool Ok)?>? _state;

    public SettingTile(Palette p, string? icon, string title, Func<(string Text, bool Ok)> hint, Control? action,
        Func<(string Text, bool Ok)?>? state = null, bool claude = false)
    {
        _p = p;
        _say = hint;
        _state = state;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(16);
        Avalonia.Automation.AutomationProperties.SetName(this, title);

        _stateDot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        _stateText = Ramp.Text("", Ramp.Body, p.Text2);
        _stateRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Children = { _stateDot, _stateText },
        };

        // The top row: the icon on the left; the state, or the switch, on the right.
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinHeight = icon is null ? 0 : 32 };
        if (icon is not null)
        {
            Control mark = claude
                ? new Border
                {
                    Width = 32,
                    Height = 32,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(p.ClaudeSoft),
                    Child = Icons.Draw(icon, p.Claude),
                }
                : Icons.Draw(icon, p.Text2);
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            mark.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(mark);
        }
        Grid.SetColumn(_stateRow, 1);
        top.Children.Add(_stateRow);
        var onTop = action is Toggle;
        if (onTop && action is not null)
        {
            action.HorizontalAlignment = HorizontalAlignment.Right;
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 1);
            top.Children.Add(action);
        }

        var name = Ramp.Text(title, Ramp.Body, p.Text, strong: true);
        name.Margin = new Thickness(0, icon is null ? 0 : 8, 0, 0);
        _hint = Ramp.Text("", Ramp.Caption, p.Text3, wrap: true);
        _hint.Margin = new Thickness(0, 4, 0, 0);

        var rows = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto") };
        rows.Children.Add(top);
        Grid.SetRow(name, 1);
        rows.Children.Add(name);
        Grid.SetRow(_hint, 2);
        rows.Children.Add(_hint);
        if (!onTop && action is not null)
        {
            action.HorizontalAlignment = HorizontalAlignment.Left;
            action.VerticalAlignment = VerticalAlignment.Bottom;
            action.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(action, 4);
            rows.Children.Add(action);
        }
        Child = rows;
        Refresh();
    }

    /// <summary>The sentence and the state, as things stand now.</summary>
    public void Refresh()
    {
        var (text, ok) = _say();
        _hint.Text = text;
        _hint.Foreground = new SolidColorBrush(ok ? _p.Ok : _p.Text3);
        _hint.IsVisible = text.Length > 0;

        if (_state?.Invoke() is { } state)
        {
            _stateText.Text = state.Text;
            _stateText.Foreground = new SolidColorBrush(state.Ok ? _p.Ok : _p.Text2);
            _stateDot.Fill = new SolidColorBrush(state.Ok ? _p.Ok : _p.Text3);
            _stateRow.IsVisible = true;
        }
        else _stateRow.IsVisible = false;
    }
}

/// <summary>
/// The picture over the Music settings: one answer, from the send to the next send, and the
/// music's level through it. It says with a line what the three choices under it say in
/// words: where in the answer the music goes down, how far, or all the way. Changing a choice
/// moves the line; the window's clock steps it (<see cref="Step"/>). The Windows HowView.
/// </summary>
public sealed class HowView : Control
{
    private const double AtDone = 0.56, AtArrives = 0.22, Back = 0.82, Slope = 0.035;

    private readonly Palette _p;
    private MusicMode _mode;
    private double _at = AtDone, _atTo = AtDone;
    private double _level = Prefs.DefaultDuckLevel / 100.0, _levelTo = Prefs.DefaultDuckLevel / 100.0;
    private bool _shown;

    public HowView(Palette p)
    {
        _p = p;
        Avalonia.Automation.AutomationProperties.SetName(this, "Where in an answer the music goes down, and how far");
    }

    /// <summary>What is chosen now. True while the line is still on its way there.</summary>
    public bool Show(MusicMode mode, DuckAt at, int percent)
    {
        _mode = mode;
        _atTo = at == DuckAt.AsItArrives ? AtArrives : AtDone;
        _levelTo = mode == MusicMode.Pause ? 0 : Math.Clamp(percent, 0, 100) / 100.0;
        if (!_shown)
        {
            _shown = true;
            _at = _atTo;
            _level = _levelTo;
        }
        InvalidateVisual();
        return Moving;
    }

    private bool Moving => Math.Abs(_at - _atTo) > 0.002 || Math.Abs(_level - _levelTo) > 0.002;

    /// <summary>One step of the line towards what is chosen. False once it is there.</summary>
    public bool Step()
    {
        if (!Moving)
        {
            _at = _atTo;
            _level = _levelTo;
            return false;
        }
        _at += (_atTo - _at) * 0.2;
        _level += (_levelTo - _level) * 0.2;
        InvalidateVisual();
        return true;
    }

    /// <summary>The music's level at a point of the answer, 0 at its start and 1 at the next one's.</summary>
    private double LevelAt(double k)
    {
        static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);
        if (k < _at) return 1;
        if (k < _at + Slope) return 1 - (1 - _level) * Ease((k - _at) / Slope);
        if (k < Back) return _level;
        if (k < Back + Slope) return _level + (1 - _level) * Ease((k - Back) / Slope);
        return 1;
    }

    public override void Render(DrawingContext g)
    {
        var p = _p;
        double width = Bounds.Width, height = Bounds.Height;
        g.DrawRectangle(new SolidColorBrush(p.Card), new Pen(new SolidColorBrush(p.Line)), new Rect(0.5, 0.5, Math.Max(0, width - 1), Math.Max(0, height - 1)), 8, 8);

        double left = 16, right = width - 16, top = 16, floor = height - 48;
        if (right - left < 120 || floor - top < 24) return;
        double X(double k) => left + k * (right - left);
        double Y(double level) => top + (1 - level) * (floor - top);

        var points = new List<Point>();
        for (var x = left; x <= right; x += 2) points.Add(new Point(x, Y(LevelAt((x - left) / (right - left)))));

        var ink = p.BrandInk;
        var under = points.Append(new Point(points[^1].X, floor + 8)).Append(new Point(left, floor + 8));
        g.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(p.IsDark ? 44 : 28), ink.R, ink.G, ink.B)), null, IntroCurve.Shape(under, close: true));
        g.DrawGeometry(null, new Pen(new SolidColorBrush(ink), 2, lineJoin: PenLineJoin.Round), IntroCurve.Shape(points, close: false));

        // Under the line: Claude writing, then the reading, between two sends.
        var barY = height - 32;
        g.DrawRectangle(new SolidColorBrush(p.Claude), null, new Rect(X(0.18), barY, X(AtDone) - X(0.18), 4), 2, 2);
        g.DrawRectangle(new SolidColorBrush(Color.FromArgb(140, ink.R, ink.G, ink.B)), null, new Rect(X(AtDone), barY, X(Back) - X(AtDone), 4), 2, 2);
        var send = new SolidColorBrush(p.Text);
        g.DrawEllipse(send, null, new Point(X(0.08), barY + 2), 3.5, 3.5);
        g.DrawEllipse(send, null, new Point(X(Back), barY + 2), 3.5, 3.5);

        var first = IntroCurve.Words(WindowText.HowSend, p.Text3);
        var labelY = height - 8 - first.Height;
        g.DrawText(first, new Point(Math.Max(left, X(0.08) - 4), labelY));
        var writes = IntroCurve.Words(WindowText.HowWrites, p.Text3);
        g.DrawText(writes, new Point(X((0.18 + AtDone) / 2) - writes.Width / 2, labelY));
        var reads = IntroCurve.Words(WindowText.HowRead, p.Text3);
        g.DrawText(reads, new Point(X((AtDone + Back) / 2) - reads.Width / 2, labelY));
        var again = IntroCurve.Words(WindowText.HowSend, p.Text3);
        g.DrawText(again, new Point(Math.Min(X(Back) - 4, right - again.Width), labelY));

        // How far down, written over the low stretch.
        var said = _mode == MusicMode.Pause ? WindowText.Level(true, MusicMode.Pause, 0) : WindowText.Percent((int)Math.Round(_level * 100));
        var level = IntroCurve.Words(said, p.Text2);
        g.DrawText(level, new Point(X((_at + Slope + Back) / 2) - level.Width / 2, Math.Max(top, Y(_level) - 6 - level.Height)));
    }
}
