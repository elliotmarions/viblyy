using System.Drawing.Imaging;
using Viblyy;
using Viblyy.Ui;

// The Windows window, drawn to PNG files: `dotnet run --project desktop/Viblyy.Snap -- <folder>`.
// The sign-in, every step of the setup, Now and Settings' Music and Connections, in each theme, with a
// morning's worth of made-up sessions. The window is made and shown at no opacity, without
// taking the keyboard, and drawn into a picture: nothing comes up on the screen. At 100 %
// whatever the screen's scale, so the pictures stand beside the Mac's (Viblyy.Mac.Snap).
//
// What is chosen in Settings on this PC is read, and shows in the pictures (the level, the
// mode); nothing is written, and no app is asked anything.

internal static class Program
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
        var folder = args.Length > 0 ? args[0] : "snap";
        Directory.CreateDirectory(folder);
        // The picture on the sign-in and the welcome stands still, at a moment an answer is being written.
        DemoStage.Still = 8400;

        var sessions = new[]
        {
            Session("claude-code", "047d27db", @"C:\code\viblyy", SessionPhase.Answered, 8),
            Session("claude-code", "bf3585c4", @"C:\code\viblyy-registry", SessionPhase.Working, 40),
        };
        var down = new TrackerView(true, sessions[0].Key, null, sessions, Now.AddSeconds(-8));
        Dip[] dips = [Answer("viblyy", 400, 330), Answer("viblyy-registry", 190, 140), Answer("viblyy", 8, null)];
        var signedOut = new AccountView(AccountStatus.SignedOut, null, false, false, null);
        var uses = new SetupUses(Code: true, Desktop: true, Browser: false);

        foreach (var theme in new[] { "dark", "light" })
        {
            Environment.SetEnvironmentVariable("VIBLYY_THEME", theme);
            Shot(folder, $"signin-{theme}", State(TrackerView.Empty, account: signedOut));
            foreach (var step in Enum.GetValues<SetupStep>())
                Shot(folder, $"setup-{(int)step}-{step.ToString().ToLowerInvariant()}-{theme}", State(TrackerView.Empty, hooks: false), w => w.ShowSetup(step, uses));
            // The last step as it goes: the music heard before any message, and the music down.
            Shot(folder, $"setup-5-try-playing-{theme}", State(TrackerView.Empty, playing: "Spotify"), w => w.ShowSetup(SetupStep.Try, uses));
            Shot(folder, $"setup-5-try-done-{theme}", State(TrackerView.Empty, playing: "Spotify"), w => w.ShowSetup(SetupStep.Try, uses, claudeSeen: true, tried: true));
            // And with everything ticked: four tiles, and the way to the extension among them.
            Shot(folder, $"setup-4-connect-all-{theme}", State(TrackerView.Empty), w => w.ShowSetup(SetupStep.Connect, SetupUses.Everything));
            Shot(folder, $"now-{theme}", State(down, playing: "Spotify", dips: dips));
            // A browser playing with no extension linked: named, at its own volume, and said to be out of reach.
            Shot(folder, $"now-unlinked-{theme}", State(down, playing: "Google Chrome", dips: dips) with
            {
                Player = new PlayerInfo("Google Chrome", null) { Title = "beats to relax to", Artist = "Lofi Girl", OutOfReach = true },
            });
            Shot(folder, $"settings-music-{theme}", State(down, playing: "Spotify", dips: dips), w => w.ShowSettingsPane(0));
            Shot(folder, $"settings-connections-{theme}", State(down, playing: "Spotify", dips: dips), w => w.ShowSettingsPane(1));
        }

        // `--film`: the welcome's picture ten times a second through its first turn, to be looked at as it moves.
        if (args.Contains("--film"))
        {
            Environment.SetEnvironmentVariable("VIBLYY_THEME", "dark");
            Directory.CreateDirectory(Path.Combine(folder, "film"));
            for (var i = 0; i < 150; i++)
            {
                DemoStage.Still = i * 100.0;
                Shot(folder, Path.Combine("film", $"welcome-{i:000}"), State(TrackerView.Empty), w => w.ShowSetup(SetupStep.Welcome, SetupUses.None));
            }
        }
        Console.WriteLine($"drawn into {Path.GetFullPath(folder)}");
        return 0;
    }

    private static SessionInfo Session(string source, string id, string cwd, SessionPhase phase, int secondsAgo) =>
        new($"{source}/{id}", source, id, cwd, phase, Now.AddSeconds(-secondsAgo));

    private static Dip Answer(string who, int startAgo, int? endAgo) =>
        new(Now.AddSeconds(-startAgo), endAgo is { } e ? Now.AddSeconds(-e) : null, who);

    private static WindowState State(TrackerView view, AccountView? account = null, string? playing = null, bool hooks = true, bool linked = false, Dip[]? dips = null) => new(
        View: view, Dips: dips ?? [], Today: new DayTotal(dips is null ? 0 : 7, TimeSpan.FromMinutes(dips is null ? 0 : 8)),
        Streak: dips is null ? 0 : 2, AllAnswers: dips is null ? 0 : 7, TodayDips: dips is null ? [] : [.. dips.Reverse()],
        Started: Now.AddHours(-2), Player: playing is null ? null : Player(playing), Playing: playing,
        HooksInstalled: hooks, LastHookSignal: hooks ? Now.AddSeconds(-8) : null, Wsl: new WslView([], [], false), BrowserLinked: linked,
        Inside: null, ClaudeLocale: "en-US", ChatGptUnrecognised: false, AutostartOn: true, NothingYet: dips is null,
        Account: account ?? AccountView.NotRequired, Now: Now, Hotkey: Hotkey.Keys);

    // `VIBLYY_SNAP_COVER=<a picture>`: the player with that cover, as a player sent it, and a made-up track.
    private static PlayerInfo Player(string name) =>
        Environment.GetEnvironmentVariable("VIBLYY_SNAP_COVER") is { Length: > 0 } cover && File.Exists(cover)
            ? new PlayerInfo(name, null) { Title = "Still", Artist = "Hov1", Cover = Players.FromBytes(File.ReadAllBytes(cover)) }
            : new PlayerInfo(name, null);

    private static void Shot(string folder, string name, WindowState state, Action<StatusWindow>? arrange = null)
    {
        using var window = new StatusWindow(() => state, WindowActions.None, SystemIcons.Application) { Quiet = true, Opacity = 0, ShowInTaskbar = false };
        window.Show();
        window.Refresh(state);
        arrange?.Invoke(window);
        Application.DoEvents();

        using var picture = new Bitmap(window.ClientSize.Width, window.ClientSize.Height);
        using (var g = Graphics.FromImage(picture)) g.Clear(window.BackColor);
        foreach (var part in window.Controls.Cast<Control>().Reverse())
            if (part.Visible) part.DrawToBitmap(picture, part.Bounds);
        picture.Save(Path.Combine(folder, $"{name}.png"), ImageFormat.Png);
        window.Quitting = true;
        window.Close();
    }
}
