using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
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
    private readonly TextBlock _desktop = Hint();
    private readonly Button _allow = new() { Content = "Allow in System Settings" };
    private readonly TextBlock _chatGpt = Hint();
    private readonly TextBlock _version = Hint();
    private readonly Button _download = new() { Classes = { "accent" } };

    // The account: a card at the top while nobody is signed in, a row at the bottom once someone is.
    private readonly StackPanel _accountCard = new() { Spacing = 8 };
    private readonly TextBlock _accountTitle = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _accountBody = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _signIn = new() { Classes = { "accent" } };
    private readonly Button _paste = new() { Content = WindowText.AccountPaste };
    private readonly TextBlock _accountProgress = Hint();
    private readonly StackPanel _accountRow = new() { Spacing = 8 };
    private readonly TextBlock _accountHint = Hint();
    private readonly Button _signOut = new() { Content = "Sign out" };
    private readonly Button _delete = new() { Content = "Delete account…" };
    private readonly StackPanel _settingsBody = new() { Spacing = 10 };
    // From a disk image or a translocated copy this card is the page (RunsFrom): every
    // choice below it would be made in an app that has to be moved first.
    private readonly StackPanel _moveCard = new() { Spacing = 8, IsVisible = false };
    private bool _deleteAsked;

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

        // macOS asks once, by its own dialog; after that the list in System Settings is the
        // only way in, so the button does both.
        _allow.Click += (_, _) =>
        {
            Accessibility.Ask();
            MenuBarApp.OpenUrl(Accessibility.SettingsUrl);
        };

        var login = new CheckBox { Content = "Open at login", IsChecked = LoginItem.IsOn() };
        login.IsCheckedChanged += (_, _) => LoginItem.Set(login.IsChecked == true, Environment.ProcessPath ?? "viblyy");

        _signIn.Click += (_, _) =>
        {
            if (_app.Account.Status == AccountStatus.NeedsCheck) _ = _app.Account.CheckAsync();
            else _app.Account.BeginSignIn(MenuBarApp.OpenUrl);
        };
        _paste.Click += async (_, _) => await PasteCodeAsync();
        _signOut.Click += (_, _) => _ = _app.Account.SignOutAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _accountCard.Children.AddRange([
            _accountTitle,
            _accountBody,
            Hint(WindowText.AccountWays),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _signIn, _paste } },
            _accountProgress,
        ]);
        _accountRow.Children.AddRange([
            _accountHint,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _signOut, _delete } },
        ]);

        // Updates: the Mac app is a download and never updates itself, so it says when a newer
        // one is out (Updates), and asking viblyy.com can be turned off.
        var checkUpdates = new CheckBox { Content = "Check for updates once a day", IsChecked = Prefs.ReadCheckUpdates() };
        checkUpdates.IsCheckedChanged += (_, _) =>
        {
            var on = checkUpdates.IsChecked == true;
            Prefs.WriteCheckUpdates(on);
            if (on) _ = _app.Updates.CheckAsync();
            Refresh();
        };
        _download.Click += (_, _) => { if (_app.Updates.Available is { } r) MenuBarApp.OpenUrl(r.Url); };

        if (RunsFrom.Body(RunsFrom.Here) is { } move)
        {
            var quit = new Button { Content = "Quit Viblyy", Classes = { "accent" } };
            quit.Click += (_, _) => _ = _app.QuitAsync();
            _moveCard.Children.AddRange([
                new TextBlock { Text = RunsFrom.Title, FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = move, TextWrapping = TextWrapping.Wrap },
                quit,
            ]);
            _moveCard.IsVisible = true;
        }

        var openLog = new Button { Content = "Open the log" };
        openLog.Click += (_, _) => Open(Path.GetDirectoryName(_app.LogPath)!);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 10,
                Children = { _moveCard, _accountCard, _settingsBody },
            },
        };
        _settingsBody.Children.AddRange(
                [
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
                    Section(WindowText.ClaudeDesktop),
                    _desktop,
                    _allow,
                    Section(WindowText.ChatGpt),
                    _chatGpt,
                    Section("Players"),
                    Hint("Spotify and Apple Music are turned down here. The first time, macOS asks whether Viblyy may control them. Music in Chrome follows through the Viblyy extension."),
                    Section("Viblyy"),
                    login,
                    _accountRow,
                    checkUpdates,
                    _download,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { openLog, _version } },
                ]);
        Refresh();
    }

    public void Refresh()
    {
        RefreshAccount();
        var view = _app.View;
        _title.Text = WindowText.Title(view);
        var why = WindowText.Why(view);
        _why.Text = string.IsNullOrEmpty(why.Bold) ? why.Rest.Trim() : $"{why.Bold}{why.Rest}";
        var installed = HooksStatus.IsInstalled();
        if (installed || string.IsNullOrEmpty(_hooks.Text))
            _hooks.Text = WindowText.Hooks(installed, _app.LastHook, DateTimeOffset.Now);
        _connect.IsVisible = !installed;

        var allowed = Accessibility.Allowed;
        _desktop.Text = DesktopHint(allowed, ClaudeLanguage.Read());
        _allow.IsVisible = !allowed;
        _chatGpt.Text = ChatGptHint(allowed, _app.Host?.ChatGpt?.Unrecognised == true);

        var release = _app.Updates?.Available;
        _download.IsVisible = release is not null;
        _download.Content = release is null ? "" : $"Download Viblyy {Updates.Show(release.Version)}";
        _version.Text = release is null ? $"Version {MenuBarApp.Version}" : $"Version {MenuBarApp.Version} · {Updates.Show(release.Version)} is out";
    }

    // While the account blocks, the card is the page: the settings would only be choices for
    // music that does not move. The Windows window does the same (AccountView.Blocks).
    private void RefreshAccount()
    {
        var account = _app.Account;
        var status = account.Status;
        var blocks = status is AccountStatus.SignedOut or AccountStatus.NeedsCheck;
        _accountCard.IsVisible = blocks && !_moveCard.IsVisible;
        _settingsBody.IsVisible = !blocks && !_moveCard.IsVisible;
        _accountTitle.Text = WindowText.AccountTitle(status);
        _accountBody.Text = WindowText.AccountBody(status);
        _signIn.Content = WindowText.AccountButton(status);
        _signIn.IsEnabled = _paste.IsEnabled = !account.Busy;
        _paste.IsVisible = status == AccountStatus.SignedOut;
        _accountProgress.Text = WindowText.AccountProgress(account.Waiting, account.Busy, account.Problem);

        _accountHint.Text = WindowText.AccountHint(status, account.Session?.Email);
        _signOut.IsVisible = _delete.IsVisible = status == AccountStatus.SignedIn;
        if (status != AccountStatus.SignedIn) ResetDelete();
    }

    private async Task PasteCodeAsync()
    {
        var text = GetTopLevel(this)?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
        if (SignInLink.CodeFrom(text) is { } code) await _app.Account.FinishSignInAsync(code);
        else _accountProgress.Text = WindowText.AccountNoCode;
    }

    // Asked in the button itself, the second press deletes: there is no system dialog to borrow
    // in Avalonia, and a question that has to be answered twice is the same safeguard.
    private async Task DeleteAsync()
    {
        if (!_deleteAsked)
        {
            _deleteAsked = true;
            _accountHint.Text = WindowText.DeleteAccountQuestion.Replace("this PC", "this Mac", StringComparison.Ordinal);
            _delete.Content = "Delete for good";
            return;
        }
        ResetDelete();
        if (await _app.Account.DeleteAsync()) _accountHint.Text = WindowText.DeleteAccountDone;
    }

    private void ResetDelete()
    {
        _deleteAsked = false;
        _delete.Content = "Delete account…";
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

    /// <summary>What Settings says about Claude Desktop's window, allowed or not: the same promise both ways.</summary>
    /// <param name="locale">
    /// Claude Desktop's language (ClaudeLanguage), null where it has never run. In any other
    /// than English its buttons are not found, and that is said before anything else, as the
    /// Windows window says it.
    /// </param>
    public static string DesktopHint(bool allowed, string? locale) =>
        locale is not null && !ClaudeLanguage.IsEnglish(locale)
            ? $"{WindowText.LanguageTitle}{WindowText.LanguageHint(ClaudeLanguage.Name(locale))}"
            : DesktopHint(allowed);

    /// <summary>
    /// What Settings says about the ChatGPT app: its chat is read from its window under the
    /// same permission as Claude Desktop's, and its Work mode needs none. When its buttons
    /// have not been found, that is said in the Windows window's words.
    /// </summary>
    public static string ChatGptHint(bool allowed, bool unrecognised) =>
        unrecognised ? $"{WindowText.ChatGptLanguageTitle}{WindowText.ChatGptLanguageHint}"
        : allowed ? "Its chat is followed through its window, the same way as Claude Desktop. Its Work mode and Codex are followed through the files Codex writes."
        : "Its Work mode and Codex are followed through the files Codex writes. Its chat is followed once Viblyy is allowed under Accessibility, above.";

    public static string DesktopHint(bool allowed) => allowed
        ? "Followed through its window. Viblyy looks for the stop button and nothing else; the chat is never read."
        : "To follow Claude Desktop, macOS has to allow Viblyy under Privacy & Security → Accessibility. Viblyy looks for the stop button and nothing else; the chat is never read.";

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
