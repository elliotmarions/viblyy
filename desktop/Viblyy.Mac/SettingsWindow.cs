using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Viblyy.Mac;

/// <summary>
/// Settings, in the first version's shape: what the music is doing, how far it goes down,
/// what happens to it and when, Claude Code, and Open at login. The words are the Windows
/// window's (WindowText), so the two apps say the same thing about the same choice. Closing
/// it leaves the app in the menu bar.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly MenuBarApp _app;
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _why = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private readonly TextBlock _levelValue = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 48 };
    private readonly TextBlock _levelHint = Hint();
    private readonly TextBlock _modeHint = Hint();
    private readonly TextBlock _whenHint = Hint();
    private readonly TextBlock _hooks = Hint();
    private readonly Button _connect = new() { Content = "Connect Claude Code" };

    public SettingsWindow(MenuBarApp app)
    {
        _app = app;
        Title = "Viblyy";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var level = Prefs.ReadDuckLevel();
        var slider = new Slider
        {
            Minimum = Prefs.MinDuckLevel,
            Maximum = Prefs.MaxDuckLevel,
            Value = level,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            Width = 300,
        };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
            var percent = (int)Math.Round(slider.Value);
            Prefs.WriteDuckLevel(percent);
            ShowLevel(percent);
        };
        ShowLevel(level);

        var mode = Prefs.ReadMode();
        var down = Choice(WindowText.WhatDown, "mode", mode == MusicMode.TurnDown, () => SetMode(MusicMode.TurnDown));
        var pause = Choice(WindowText.WhatPause, "mode", mode == MusicMode.Pause, () => SetMode(MusicMode.Pause));
        _modeHint.Text = WindowText.ModeHint(mode);

        var when = Prefs.ReadDuckAt();
        var done = Choice(WindowText.WhenDone, "when", when == DuckAt.WhenDone, () => SetDuckAt(DuckAt.WhenDone));
        var arrives = Choice(WindowText.WhenArrives, "when", when == DuckAt.AsItArrives, () => SetDuckAt(DuckAt.AsItArrives));
        _whenHint.Text = WindowText.DuckAtHint(when);

        _connect.Click += (_, _) =>
        {
            var outcome = ClaudeCodeHooks.Install(HooksStatus.SettingsPath, Environment.ProcessPath ?? "viblyy");
            _hooks.Text = outcome.Message;
            Refresh();
        };

        var login = new CheckBox { Content = "Open at login", IsChecked = LoginItem.IsOn() };
        login.IsCheckedChanged += (_, _) => LoginItem.Set(login.IsChecked == true, Environment.ProcessPath ?? "viblyy");

        var openLog = new Button { Content = "Open the log" };
        openLog.Click += (_, _) => Open(Path.GetDirectoryName(_app.LogPath)!);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 10,
                Children =
                {
                    _title,
                    _why,
                    Section("Turn down to"),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { slider, _levelValue } },
                    _levelHint,
                    Section("What happens to the music"),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { down, pause } },
                    _modeHint,
                    Section("When the music goes down"),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { done, arrives } },
                    _whenHint,
                    Section(WindowText.ClaudeCode),
                    _hooks,
                    _connect,
                    Section("Players"),
                    Hint("Spotify and Apple Music are turned down here. The first time, macOS asks whether Viblyy may control them. Music in Chrome follows through the Viblyy extension."),
                    Section("Viblyy"),
                    login,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { openLog, Hint($"Version {MenuBarApp.Version}") } },
                },
            },
        };
        Refresh();
    }

    public void Refresh()
    {
        var view = _app.View;
        _title.Text = WindowText.Title(view);
        var why = WindowText.Why(view);
        _why.Text = string.IsNullOrEmpty(why.Bold) ? why.Rest.Trim() : $"{why.Bold}{why.Rest}";
        var installed = HooksStatus.IsInstalled();
        if (installed || string.IsNullOrEmpty(_hooks.Text))
            _hooks.Text = WindowText.Hooks(installed, _app.LastHook, DateTimeOffset.Now);
        _connect.IsVisible = !installed;
    }

    private void ShowLevel(int percent)
    {
        _levelValue.Text = WindowText.Percent(percent);
        _levelHint.Text = WindowText.DuckLevelHint(percent);
    }

    private void SetMode(MusicMode mode)
    {
        Prefs.WriteMode(mode);
        _modeHint.Text = WindowText.ModeHint(mode);
    }

    private void SetDuckAt(DuckAt mode)
    {
        if (_app.Host is { } host) host.SetDuckAt(mode);
        else Prefs.WriteDuckAt(mode);
        _whenHint.Text = WindowText.DuckAtHint(mode);
    }

    private static RadioButton Choice(string text, string group, bool on, Action chosen)
    {
        var button = new RadioButton { Content = text, GroupName = group, IsChecked = on };
        button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) chosen(); };
        return button;
    }

    private static TextBlock Section(string text) =>
        new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 0) };

    private static TextBlock Hint(string? text = null) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { path }, UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
