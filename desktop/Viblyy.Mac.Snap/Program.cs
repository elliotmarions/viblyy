using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Viblyy;
using Viblyy.Mac.Ui;

// The Mac window, drawn to PNG files: `dotnet run --project desktop/Viblyy.Mac.Snap -- <folder>`.
// Each page in each theme, with a morning's worth of made-up sessions, and the sign-in card.
// No window opens, nothing is read from the Mac it runs on, and the settings are its own.

var folder = args.Length > 0 ? args[0] : "snap";
// `--scale 2` draws every page at twice the size, for a picture meant for a Retina screen.
var scale = Array.IndexOf(args, "--scale") is var flag and >= 0 && flag + 1 < args.Length ? int.Parse(args[flag + 1]) : 1;
Directory.CreateDirectory(folder);

AppBuilder.Configure<SnapApp>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var now = new DateTimeOffset(2026, 10, 5, 10, 30, 0, TimeSpan.FromHours(2));
SessionInfo Session(string source, string? id, string? cwd, SessionPhase phase, int secondsAgo) =>
    new($"{source}/{id}", source, id, cwd, phase, now.AddSeconds(-secondsAgo));
var sessions = new[]
{
    Session("claude-code", "047d27db", "/Users/elliot/code/viblyy", SessionPhase.Answered, 8),
    Session("claude-code", "bf3585c4", "/Users/elliot/code/viblyy-registry", SessionPhase.Working, 40),
    Session(Sources.ClaudeDesktop, Sources.ClaudeDesktopChat, null, SessionPhase.Waiting, 90),
};
var down = new TrackerView(true, sessions[0].Key, null, sessions, now.AddSeconds(-8));
Dip Answer(string who, int startAgo, int? endAgo) => new(now.AddSeconds(-startAgo), endAgo is { } e ? now.AddSeconds(-e) : null, who);
var dips = new[]
{
    Answer("viblyy", 400, 330), Answer("Claude Desktop", 290, 230), Answer("viblyy-registry", 190, 140), Answer("viblyy", 8, null),
};
var spotify = new PlayerInfo("Spotify", null);
var data = new NowData(dips, new DayTotal(7, TimeSpan.FromMinutes(8)), 2, 7,
    [.. dips.Reverse(), Answer("viblyy", 3000, 2900), Answer("viblyy", 4000, 3950), Answer("Claude Desktop", 5000, 4930)],
    now.AddHours(-2), spotify, NothingYet: false);
var quiet = data with { Dips = dips[..3], TodayDips = [.. dips[..3].Reverse()], Player = spotify };
var up = new TrackerView(false, null, null, sessions.Skip(1).ToList());

WindowView View(TrackerView view, NowData? now_ = null, AccountStatus account = AccountStatus.NotRequired, bool allowed = true) => new(
    View: view, Now: now, Data: now_ ?? NowData.Empty, HooksInstalled: true, LastHook: now.AddSeconds(-8), DesktopAllowed: allowed, ClaudeLocale: "en-US",
    ChatGptUnrecognised: false, BrowserLinked: true, OpenAtLogin: true, Account: account,
    Email: account == AccountStatus.SignedIn ? "elliot@example.com" : null, AccountBusy: false, AccountWaiting: false,
    AccountProblem: null, NewVersion: null, MoveBody: null, Version: "0.1.0");

foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
{
    Prefs.WriteTheme(theme);
    var name = theme.ToString().ToLowerInvariant();
    Shot($"now-{name}", View(down, data), settings: false, height: 1300);
    Shot($"now-up-{name}", View(up, quiet), settings: false, height: 1150);
    Shot($"now-first-{name}", View(TrackerView.Empty), settings: false);
    Shot($"settings-{name}", View(down, data, AccountStatus.SignedIn), settings: true, height: 1500);
    Shot($"signin-{name}", View(TrackerView.Empty, account: AccountStatus.SignedOut), settings: false);
    // The setup's steps, as someone who uses Claude Code and Claude Desktop sees them.
    var uses = new SetupUses(Code: true, Desktop: true, Browser: false);
    foreach (var step in Enum.GetValues<SetupStep>())
        Shot($"setup-{(int)step}-{step.ToString().ToLowerInvariant()}-{name}", View(TrackerView.Empty, allowed: false), settings: false, setup: (step, uses));
}
Console.WriteLine($"drawn into {Path.GetFullPath(folder)}");
return 0;

void Shot(string name, WindowView view, bool settings, int height = 640, (SetupStep Step, SetupUses Uses)? setup = null)
{
    var window = new ViblyyWindow(() => view, WindowActions.None) { Height = height };
    if (settings) window.ShowSettings();
    if (setup is { } at) window.ShowSetup(at.Step, at.Uses);
    window.Show();
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Dispatcher.UIThread.RunJobs();
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"nothing was drawn for {name}");
    if (scale == 1)
        frame.Save(Path.Combine(folder, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    else
    {
        // The frame is the window at one pixel a point. The same window, drawn again into a larger bitmap.
        var size = new PixelSize(frame.PixelSize.Width * scale, frame.PixelSize.Height * scale);
        using var large = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        large.Render(window);
        large.Save(Path.Combine(folder, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
    window.Close();
}

internal sealed class SnapApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
}
