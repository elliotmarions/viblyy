using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Viblyy.Mac.Ui;

/// <summary>
/// The Windows window's type ramp (Viblyy/Ui/Theme.cs) in the Mac's own face: the same sizes,
/// Regular for text and Semibold for titles, never Bold.
/// </summary>
public static class Ramp
{
    public const double Caption = 12;
    public const double Body = 14;
    public const double Subtitle = 20;
    public const double Title = 28;

    public static TextBlock Text(string? text, double size, Color ink, bool strong = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = new SolidColorBrush(ink),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        LineHeight = Line(size),
    };

    /// <summary>The line a size stands on: the Windows fonts' own heights, 16 for 12 and 20 for 14.</summary>
    public static double Line(double size) => Math.Round(size * 1.36);

    /// <summary>A sentence whose first words are strong: "vibly answered in Claude Code. …".</summary>
    public static void Sentence(TextBlock block, string? strong, string rest, Palette p)
    {
        block.Inlines = [];
        if (!string.IsNullOrEmpty(strong))
            block.Inlines.Add(new Run(strong) { FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(p.Text) });
        block.Inlines.Add(new Run(rest) { Foreground = new SolidColorBrush(p.Text2) });
    }
}

public enum ButtonKind { Standard, Primary, Subtle, Cover }

/// <summary>
/// The window's button: the Windows FluentButton's kinds in the palette's colours. A Button
/// underneath, so the keyboard, the focus ring and VoiceOver are the system's. The cover's
/// kind is the one button of the sign-in and of the welcome: taller, in the text's own
/// colour with the page's for its ink, as the site's button is when pointed at, and an
/// arrow that leans the way it leads.
/// </summary>
public sealed class PushButton : Button
{
    private readonly Palette _p;
    private readonly ButtonKind _kind;
    private const string Arrow = "M3.5 8h9 M8.75 4.25l3.75 3.75l-3.75 3.75";

    private Border? _face;
    private TextBlock? _label;
    private Control? _arrow;
    private readonly string? _icon;
    private string _text;

    /// <param name="icon">An icon alone, with no words: the Windows FluentButton's glyph, as on the tip's cross.</param>
    public PushButton(Palette p, string text, ButtonKind kind = ButtonKind.Standard, string? icon = null)
    {
        _p = p;
        _kind = kind;
        _text = text;
        _icon = icon;
        VerticalAlignment = VerticalAlignment.Center;
        Template = new FuncControlTemplate<PushButton>((b, _) => b.Build());
    }

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            if (_label is not null) _label.Text = value;
        }
    }

    private Control Build()
    {
        _label = new TextBlock
        {
            Text = _text,
            FontSize = Ramp.Body,
            FontWeight = _kind == ButtonKind.Primary ? FontWeight.SemiBold : FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (_kind == ButtonKind.Cover)
        {
            _label.FontSize = 18;
            _label.FontWeight = FontWeight.SemiBold;
            _arrow = Icons.Draw(Arrow, _p.Page, 20);
            _arrow.VerticalAlignment = VerticalAlignment.Center;
            _face = new Border
            {
                Height = 44,
                Padding = new Thickness(20, 0, 18, 0),
                CornerRadius = new CornerRadius(12),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _label, _arrow } },
            };
            Paint();
            return _face;
        }
        _face = _icon is null
            ? new Border { Height = 32, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = _label }
            : new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = Icons.Draw(_icon, _p.Text2) };
        Paint();
        return _face;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty || change.Property == IsPressedProperty || change.Property == IsEffectivelyEnabledProperty) Paint();
    }

    private void Paint()
    {
        if (_face is null || _label is null) return;
        if (_kind == ButtonKind.Cover)
        {
            var face = !IsEffectivelyEnabled ? Palette.Mix(_p.Text, _p.Page, 0.55) : IsPressed ? Palette.Mix(_p.Text, _p.Page, 0.25) : IsPointerOver ? Palette.Mix(_p.Text, _p.Page, 0.10) : _p.Text;
            _face.Background = new SolidColorBrush(face);
            _label.Foreground = new SolidColorBrush(_p.Page);
            // The arrow leans the way it leads while the button is pointed at.
            if (_arrow is not null) _arrow.RenderTransform = new TranslateTransform(IsPointerOver && IsEffectivelyEnabled ? 3 : 0, 0);
            return;
        }
        var (fill, border, ink) = _kind switch
        {
            ButtonKind.Primary => (_p.Brand, (Color?)_p.BrandEdge, _p.OnBrand),
            ButtonKind.Subtle => (Colors.Transparent, null, _p.Text),
            _ => (_p.CardHover, (Color?)_p.Line2, _p.Text),
        };
        var plain = _kind == ButtonKind.Subtle && !IsPointerOver && !IsPressed;
        if (!IsEffectivelyEnabled) (fill, border, ink) = (_kind == ButtonKind.Subtle ? Colors.Transparent : _p.CardHover, _kind == ButtonKind.Subtle ? null : _p.Line, _p.Text3);
        else if (_kind == ButtonKind.Subtle && !plain) fill = _p.CardHover;
        else if (IsPressed) fill = Palette.Mix(fill, _p.Page, 0.35);
        else if (IsPointerOver) fill = _kind == ButtonKind.Primary ? Palette.Mix(fill, Colors.White, 0.08) : Palette.Mix(fill, _p.Line2, 0.45);

        _face.Background = new SolidColorBrush(fill);
        _face.BorderBrush = border is { } edge ? new SolidColorBrush(edge) : Brushes.Transparent;
        _label.Foreground = new SolidColorBrush(ink);
    }
}

/// <summary>The Windows ToggleSwitch: "On" or "Off" in words, and the switch beside them.</summary>
public sealed class Toggle : ToggleButton
{
    private readonly Palette _p;
    private Border? _track;
    private Ellipse? _knob;
    private TextBlock? _word;

    public Toggle(Palette p, string name, bool on)
    {
        _p = p;
        IsChecked = on;
        VerticalAlignment = VerticalAlignment.Center;
        Avalonia.Automation.AutomationProperties.SetName(this, name);
        Template = new FuncControlTemplate<Toggle>((t, _) => t.Build());
    }

    public bool On => IsChecked == true;

    private Control Build()
    {
        _word = Ramp.Text("", Ramp.Body, _p.Text2);
        _word.VerticalAlignment = VerticalAlignment.Center;
        _knob = new Ellipse { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        _track = new Border { Width = 40, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(3, 0), Child = _knob };
        Paint();
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Background = Brushes.Transparent, Children = { _word, _track } };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty || change.Property == IsPointerOverProperty) Paint();
    }

    private void Paint()
    {
        if (_track is null || _knob is null || _word is null) return;
        _word.Text = On ? "On" : "Off";
        _track.Background = new SolidColorBrush(On ? (IsPointerOver ? Palette.Mix(_p.Brand, Colors.White, 0.08) : _p.Brand) : Colors.Transparent);
        _track.BorderBrush = new SolidColorBrush(On ? _p.BrandEdge : _p.Text2);
        _knob.Fill = new SolidColorBrush(On ? _p.OnBrand : _p.Text2);
        _knob.HorizontalAlignment = On ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }
}

/// <summary>The Windows Segmented control: two or three choices in one frame, the chosen one filled.</summary>
public sealed class Segmented : Border
{
    private readonly List<Segment> _segments = [];
    private bool _setting;

    public Segmented(Palette p, string name, int selected, params string[] choices)
    {
        Height = 32;
        Padding = new Thickness(2);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        BorderBrush = new SolidColorBrush(p.Line2);
        VerticalAlignment = VerticalAlignment.Center;
        Avalonia.Automation.AutomationProperties.SetName(this, name);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var segment = new Segment(p, choices[i]) { IsChecked = i == selected };
            // The segment clicked is checked before the others are unchecked, so Selected would
            // still find the old one: the others are unchecked first, as in TabBar.
            segment.IsCheckedChanged += (_, _) =>
            {
                if (segment.IsChecked != true || _setting) return;
                Selected = index;
                Chosen?.Invoke(this, EventArgs.Empty);
            };
            _segments.Add(segment);
            row.Children.Add(segment);
        }
        Child = row;
    }

    public event EventHandler? Chosen;

    public int Selected
    {
        get => _segments.FindIndex(s => s.IsChecked == true);
        set
        {
            _setting = true;
            for (var i = 0; i < _segments.Count; i++) _segments[i].IsChecked = i == value;
            _setting = false;
        }
    }

    private sealed class Segment : RadioButton
    {
        private readonly Palette _p;
        private readonly string _text;
        private Border? _face;
        private TextBlock? _label;

        public Segment(Palette p, string text)
        {
            _p = p;
            _text = text;
            Template = new FuncControlTemplate<Segment>((s, _) => s.Build());
        }

        private Control Build()
        {
            _label = new TextBlock { Text = _text, FontSize = Ramp.Body, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _face = new Border { Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Child = _label };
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
            if (_face is null || _label is null) return;
            var on = IsChecked == true;
            _face.Background = new SolidColorBrush(on ? _p.Brand : IsPointerOver ? _p.CardHover : Colors.Transparent);
            _face.BorderBrush = new SolidColorBrush(on ? _p.BrandEdge : Colors.Transparent);
            _label.Foreground = new SolidColorBrush(on ? _p.OnBrand : _p.Text);
            _label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }
}

/// <summary>"Turn down to": the level in words, and a slider in the palette's colours.</summary>
public sealed class LevelSlider : StackPanel
{
    private readonly TextBlock _value;
    private readonly Slider _slider;
    private readonly Func<int, string> _show;

    public LevelSlider(Palette p, string name, int min, int max, int value, Func<int, string> show)
    {
        _show = show;
        Orientation = Orientation.Horizontal;
        Spacing = 16;
        VerticalAlignment = VerticalAlignment.Center;
        _value = Ramp.Text(show(value), Ramp.Body, p.Text2);
        _value.VerticalAlignment = VerticalAlignment.Center;
        _value.MinWidth = 44;
        _value.TextAlignment = TextAlignment.Right;
        _slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 216, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(_slider, name);
        var ink = new SolidColorBrush(p.BrandInk);
        var track = new SolidColorBrush(p.Line2);
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            _slider.Resources[$"SliderTrackValueFill{state}"] = ink;
            _slider.Resources[$"SliderTrackFill{state}"] = track;
            _slider.Resources[$"SliderThumbBackground{state}"] = ink;
        }
        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            _value.Text = _show(Value);
            Moved?.Invoke(this, EventArgs.Empty);
        };
        Children.Add(_value);
        Children.Add(_slider);
    }

    public event EventHandler? Moved;

    public int Value => (int)Math.Round(_slider.Value);
}

/// <summary>A card: the page's raised surface, a line around it.</summary>
public sealed class Card : Border
{
    public Card(Palette p, Control child, double radius = 12, double padding = 24)
    {
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(radius);
        Padding = new Thickness(padding);
        Child = child;
    }
}

/// <summary>
/// One setting: its icon, its name, a line under it that says what holds now, and the control
/// at the right. The Windows SettingRow, with a line that may wrap where a Mac's is longer.
/// </summary>
public sealed class SettingRow : Border
{
    private readonly Palette _p;
    private readonly TextBlock _detail;
    private readonly Func<(string Text, bool Ok)> _say;

    public SettingRow(Palette p, string icon, string title, Func<(string Text, bool Ok)> detail, Control? action)
    {
        _p = p;
        _say = detail;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        MinHeight = 64;
        Avalonia.Automation.AutomationProperties.SetName(this, title);

        var glyph = Icons.Draw(icon, p.Text2);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        _detail = Ramp.Text("", Ramp.Caption, p.Text3, wrap: true);
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 12),
            Spacing = 1,
            Children = { Ramp.Text(title, Ramp.Body, p.Text), _detail },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("64,*,Auto") };
        grid.Children.Add(glyph);
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        if (action is not null)
        {
            action.Margin = new Thickness(16, 0);
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 2);
            grid.Children.Add(action);
        }
        else words.Margin = new Thickness(0, 12, 16, 12);
        Child = grid;
        Refresh();
    }

    public void Refresh()
    {
        var (text, ok) = _say();
        _detail.Text = text;
        _detail.Foreground = new SolidColorBrush(ok ? _p.Ok : _p.Text3);
        _detail.IsVisible = text.Length > 0;
    }
}

/// <summary>A section's name over its rows, and now and then a word at the right.</summary>
public sealed class SectionHeader : Grid
{
    private readonly TextBlock _hint;
    private readonly Func<string> _say;

    public SectionHeader(Palette p, string title, Func<string>? hint = null)
    {
        _say = hint ?? (() => "");
        Margin = new Thickness(0, 20, 0, 4);
        _hint = Ramp.Text("", Ramp.Caption, p.Text3);
        _hint.HorizontalAlignment = HorizontalAlignment.Right;
        _hint.VerticalAlignment = VerticalAlignment.Bottom;
        Children.Add(Ramp.Text(title, Ramp.Body, p.Text, strong: true));
        Children.Add(_hint);
        Refresh();
    }

    public void Refresh() => _hint.Text = _say();
}

/// <summary>The row of tabs under the title bar: Now and Settings. A pill under the selected one.</summary>
public sealed class TabBar : StackPanel
{
    private readonly List<Tab> _tabs = [];

    public TabBar(Palette p, params string[] names)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        Height = 44;
        Avalonia.Automation.AutomationProperties.SetName(this, "Pages");
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            var tab = new Tab(p, names[i]) { IsChecked = i == 0 };
            // The tab clicked is checked before the others are unchecked, so asking which tab is
            // checked then still finds the old one: say which one it was instead.
            tab.IsCheckedChanged += (_, _) =>
            {
                if (tab.IsChecked != true) return;
                Selected = index;
                SelectionChanged?.Invoke(this, index);
            };
            _tabs.Add(tab);
            Children.Add(tab);
        }
    }

    /// <summary>The page chosen, by its place in the row.</summary>
    public event EventHandler<int>? SelectionChanged;

    public int Selected
    {
        get => _tabs.FindIndex(t => t.IsChecked == true);
        set { for (var i = 0; i < _tabs.Count; i++) _tabs[i].IsChecked = i == value; }
    }

    private sealed class Tab : RadioButton
    {
        private readonly Palette _p;
        private readonly string _text;
        private TextBlock? _label;
        private Border? _pill;

        public Tab(Palette p, string text)
        {
            _p = p;
            _text = text;
            Template = new FuncControlTemplate<Tab>((t, _) => t.Build());
        }

        private Control Build()
        {
            _label = new TextBlock { Text = _text, FontSize = Ramp.Body, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 8) };
            _pill = new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(_p.BrandInk), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
            // A strong word is wider than a plain one: the tab keeps the strong one's width, so
            // choosing a page does not move the next tab.
            var widest = new TextBlock { Text = _text, FontSize = Ramp.Body, FontWeight = FontWeight.SemiBold, Opacity = 0, Margin = new Thickness(12, 0, 12, 8), VerticalAlignment = VerticalAlignment.Center };
            Paint();
            return new Grid { Background = Brushes.Transparent, Children = { widest, _label, _pill } };
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsCheckedProperty || change.Property == IsPointerOverProperty) Paint();
        }

        private void Paint()
        {
            if (_label is null || _pill is null) return;
            var on = IsChecked == true;
            _label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            _label.Foreground = new SolidColorBrush(on || IsPointerOver ? _p.Text : _p.Text2);
            _pill.IsVisible = on;
        }
    }
}

/// <summary>The Windows InfoBar: a notice with the thing that fixes it beside it.</summary>
public sealed class InfoBar : Border
{
    public InfoBar(Palette p, string strong, string rest, Control? action)
    {
        Background = new SolidColorBrush(p.InfoBack);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(16, 14);
        var icon = Icons.Draw(Icons.Info, p.InfoInk);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 12, 0);
        var words = new TextBlock { FontSize = Ramp.Body, LineHeight = Ramp.Line(Ramp.Body), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Ramp.Sentence(words, strong, rest, p);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        grid.Children.Add(icon);
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        if (action is not null)
        {
            action.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(action, 2);
            grid.Children.Add(action);
        }
        Child = grid;
    }
}

/// <summary>
/// A session in the Following card: its tile, its name, where it runs, and what it is doing.
/// Pointing at it shows the button that makes it the only session that moves the music, in
/// the place of what it is doing: the card is half the window wide, with room for one of the
/// two. The Windows SessionRow.
/// </summary>
public sealed class SessionRow : Border
{
    /// <summary>A row's height, which the window counts with when it says how many answers fit under the sessions.</summary>
    public const double Tall = 56;

    private readonly Palette _p;
    private readonly PushButton _only;
    private readonly StackPanel _status;

    /// <param name="ruled">A line over the row: every row but the first, which stands under the card's own.</param>
    public SessionRow(Palette p, SessionInfo session, string detail, bool locked, Action follow, bool ruled)
    {
        _p = p;
        Background = new SolidColorBrush(p.Card);
        BorderBrush = new SolidColorBrush(p.Line);
        BorderThickness = new Thickness(0, ruled ? 1 : 0, 0, 0);
        Height = Tall;
        var phase = WindowText.Phase(session.Phase);
        Avalonia.Automation.AutomationProperties.SetName(this, $"{TrayText.Name(session)}, {detail}, {phase}");

        var tile = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(p.ClaudeSoft),
            Margin = new Thickness(16, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Icons.Draw(Icons.For(session), p.Claude),
        };
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Ramp.Text(TrayText.Name(session), Ramp.Body, p.Text, strong: true), Ramp.Text(detail, Ramp.Caption, p.Text3) },
        };
        // Seen only while pointed at, as on Windows, but there for the keyboard all along:
        // a button that is not there cannot be tabbed to.
        _only = new PushButton(p, locked ? "Follow every session" : "Follow only this") { Opacity = 0, Margin = new Thickness(12, 0, 16, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _only.Click += (_, _) => follow();
        _only.GotFocus += (_, _) => Track();
        _only.LostFocus += (_, _) => Track();
        var (dot, ink) = session.Phase switch
        {
            SessionPhase.Working => (p.Ok, p.Text2),
            SessionPhase.Waiting => (p.Warn, p.Warn),
            _ => (p.BrandInk, p.Text2),
        };
        _status = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(16, 0, 16, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(dot), VerticalAlignment = VerticalAlignment.Center },
                Ramp.Text(phase, Ramp.Body, ink),
            },
        };
        // The status and the button share a place: one is seen, the other is not.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        grid.Children.Add(tile);
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        Grid.SetColumn(_status, 2);
        grid.Children.Add(_status);
        Grid.SetColumn(_only, 2);
        grid.Children.Add(_only);
        Child = grid;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty) Track();
    }

    private void Track()
    {
        var shown = IsPointerOver || _only.IsFocused;
        _only.Opacity = shown ? 1 : 0;
        _status.Opacity = shown ? 0 : 1;
        Background = new SolidColorBrush(shown ? _p.CardHover : _p.Card);
    }
}
