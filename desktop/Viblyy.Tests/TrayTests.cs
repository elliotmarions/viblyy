using System.Collections.Concurrent;
using Microsoft.Win32;

namespace Viblyy.Tests;

/// <summary>
/// D7: what the tray says and what it changes. The tray itself needs a desktop; everything
/// it shows and every setting it writes is tested here without one.
/// </summary>
public class TrayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static SessionInfo Session(string id, string cwd, SessionPhase phase) =>
        new($"claude-code/{id}", "claude-code", id, cwd, phase, T0);

    [Fact]
    public void The_status_names_the_folder_that_put_the_music_down()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Handle(new Signal("claude-code", "turn-start", "a", @"C:\work\vibly"), T0);
        tracker.Handle(new Signal("claude-code", "turn-end", "a", @"C:\work\vibly"), T0);
        tracker.Tick(T0);

        Assert.Equal("Music down — vibly answered", TrayText.Status(TrackerView.Of(tracker)));
    }

    [Fact]
    public void The_status_says_when_the_music_is_down_for_an_approval()
    {
        var tracker = new TurnTracker(TimeSpan.Zero, TimeSpan.Zero);
        tracker.Handle(new Signal("claude-code", "waiting", "a", "C:/work/site/"), T0);
        tracker.Tick(T0);

        Assert.Equal("Music down — site is waiting for your approval", TrayText.Status(TrackerView.Of(tracker)));
    }

    [Fact]
    public void A_send_clears_who_put_the_music_down()
    {
        var tracker = new TurnTracker(TimeSpan.Zero);
        tracker.Handle(new Signal("claude-code", "turn-end", "a", "C:/w/a"), T0);
        tracker.Tick(T0);
        Assert.Equal("claude-code/a", tracker.DuckedFor);

        tracker.Handle(new Signal("claude-code", "turn-start", "a", "C:/w/a"), T0);
        Assert.Null(tracker.DuckedFor);
        Assert.StartsWith("Music playing", TrayText.Status(TrackerView.Of(tracker)));
    }

    [Fact]
    public void The_status_before_any_session_says_so()
    {
        Assert.Equal("Music playing — no Claude session yet", TrayText.Status(TrackerView.Empty));
    }

    [Fact]
    public void A_lock_is_named_in_the_status()
    {
        var view = new TrackerView(false, null, "claude-code/b",
            [Session("a", "C:/w/one", SessionPhase.Working), Session("b", "C:/w/two", SessionPhase.Answered)]);

        Assert.Equal("Music playing — following 2 sessions · only two", TrayText.Status(view));
    }

    [Fact]
    public void A_session_label_carries_folder_phase_and_a_short_id()
    {
        Assert.Equal("vibly — waiting for approval  (9fe7aba3)",
            TrayText.Label(Session("9fe7aba3-40ac-499d-9610-7f2c4fd36e21", @"C:\Users\ellio\vibly", SessionPhase.Waiting)));
    }

    [Fact]
    public void The_tooltip_stays_inside_what_Windows_allows()
    {
        var long_ = new string('x', 300);
        var view = new TrackerView(true, "claude-code/a", null, [Session("a", $"C:/{long_}", SessionPhase.Answered)]);

        var tip = TrayText.Tooltip(view);
        Assert.True(tip.Length <= TrayText.TooltipMax, $"{tip.Length} characters");
        Assert.StartsWith("Music down", tip);
        Assert.EndsWith("…\nViblyy", tip);
    }

    [Fact]
    public void The_tooltip_says_what_happens_before_whose_icon_it_is()
    {
        Assert.Equal("Music playing — no Claude session yet\nViblyy", TrayText.Tooltip(TrackerView.Empty));
    }

    [Fact]
    public void An_answer_on_its_way_shows_while_the_music_still_plays()
    {
        var view = new TrackerView(false, null, null,
            [Session("a", "C:/w/site", SessionPhase.Answered), Session("b", "C:/w/vibly", SessionPhase.Working)]);

        Assert.Equal(TrayState.Working, TrayText.State(view, T0));
        Assert.Equal("Music playing — vibly is answering", TrayText.Status(view));
    }

    [Fact]
    public void Working_elsewhere_says_nothing_while_one_session_is_followed()
    {
        var view = new TrackerView(false, null, "claude-code/a",
            [Session("a", "C:/w/site", SessionPhase.Answered), Session("b", "C:/w/vibly", SessionPhase.Working)]);

        Assert.Null(TrayText.Answering(view));
        Assert.Equal(TrayState.Playing, TrayText.State(view, T0));
    }

    [Fact]
    public void Down_wins_over_working_and_a_pause_over_both()
    {
        var working = Session("b", "C:/w/vibly", SessionPhase.Working);
        Assert.Equal(TrayState.Down, TrayText.State(new TrackerView(true, "claude-code/b", null, [working]), T0));
        Assert.Equal(TrayState.Paused, TrayText.State(new TrackerView(true, "claude-code/b", null, [working], PausedUntil: T0.AddHours(1)), T0));
        Assert.Equal(TrayState.Working, TrayText.State(new TrackerView(false, null, null, [working], PausedUntil: T0.AddHours(-1)), T0));
    }

    [Fact]
    public void A_pause_is_the_status_until_it_runs_out()
    {
        var view = new TrackerView(false, null, null, [], PausedUntil: DateTimeOffset.MaxValue);
        Assert.Equal("Paused until you resume it — the music stays up", TrayText.Status(view, T0));
    }

    [Fact]
    public async Task A_lock_from_the_menu_reaches_the_tracker_through_the_loop()
    {
        var views = new ConcurrentQueue<TrackerView>();
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var loop = new TurnLoop(new TurnTracker(), _ => { }, onChanged: v =>
        {
            views.Enqueue(v);
            if (v.LockedTo == "claude-code/b") locked.TrySetResult();
        });
        var running = loop.RunAsync(cts.Token);

        loop.Post(new Signal("claude-code", "turn-start", "a", "C:/w/a"));
        loop.Post(new Signal("claude-code", "turn-start", "b", "C:/w/b"));
        loop.Post(t => t.Lock("claude-code/b"));

        await locked.Task.WaitAsync(Patience);
        Assert.Equal(2, views.Last().Sessions.Count);

        await cts.CancelAsync();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public void Start_with_Windows_writes_this_exes_path_and_removes_it_again()
    {
        var keyPath = $@"Software\Viblyy.Tests\{Guid.NewGuid():N}";
        const string exe = @"C:\Program Files\Viblyy\viblyy.exe";
        try
        {
            Assert.False(Autostart.IsOn(exe, keyPath));

            Autostart.Set(true, exe, keyPath);
            Assert.True(Autostart.IsOn(exe, keyPath));
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal("\"C:\\Program Files\\Viblyy\\viblyy.exe\" tray --autostart", key!.GetValue(Autostart.ValueName));

            Autostart.Set(false, exe, keyPath);
            Assert.False(Autostart.IsOn(exe, keyPath));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void An_exe_that_has_moved_is_not_the_one_that_starts_with_Windows()
    {
        var keyPath = $@"Software\Viblyy.Tests\{Guid.NewGuid():N}";
        try
        {
            Autostart.Set(true, @"C:\Old\viblyy.exe", keyPath);
            Assert.False(Autostart.IsOn(@"C:\New\viblyy.exe", keyPath));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }
}
