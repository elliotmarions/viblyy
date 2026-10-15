namespace Viblyy.Tests;

/// <summary>
/// The state machine with a clock of its own: no timers, no audio, and every rule from
/// docs/desktop.md as a test that says it in its name.
/// </summary>
public class TurnTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(TurnTracker.GraceMs);

    private readonly TurnTracker _tracker = new();

    private static Signal S(string ev, string session = "a", string? cwd = null) => new("claude-code", ev, session, cwd);
    private static string Key(string session) => $"claude-code/{session}";
    private static DateTimeOffset At(double ms) => T0.AddMilliseconds(ms);

    private IReadOnlyList<TurnCommand> Send(Signal s, double atMs) => _tracker.Handle(s, At(atMs));
    private IReadOnlyList<TurnCommand> Tick(double atMs) => _tracker.Tick(At(atMs));

    private static void IsOnly(CommandKind kind, IReadOnlyList<TurnCommand> commands) =>
        Assert.Equal(kind, Assert.Single(commands).Kind);

    private void DuckedAfter(double endAtMs)
    {
        Assert.Empty(Send(S("turn-end"), endAtMs));
        IsOnly(CommandKind.Duck, Tick(endAtMs + TurnTracker.GraceMs));
    }

    [Fact]
    public void An_end_ducks_once_the_grace_has_run_out_and_not_before()
    {
        Assert.Empty(Send(S("turn-start"), 0));
        Assert.Empty(Send(S("turn-end"), 5000));

        Assert.Equal(At(5000) + Grace, _tracker.NextDue);
        Assert.Empty(Tick(5000 + TurnTracker.GraceMs - 1));
        IsOnly(CommandKind.Duck, Tick(5000 + TurnTracker.GraceMs));
        Assert.True(_tracker.Ducked);
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void A_send_inside_the_grace_cancels_the_duck_and_nothing_moves()
    {
        Send(S("turn-end"), 0);

        Assert.Empty(Send(S("turn-start"), 500));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Tick(10_000));
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void A_send_after_the_duck_restores_once()
    {
        DuckedAfter(0);

        IsOnly(CommandKind.Restore, Send(S("turn-start"), 60_000));
        Assert.Empty(Send(S("turn-start"), 61_000));
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void A_second_end_inside_the_grace_does_not_push_the_duck_further_out()
    {
        Send(S("turn-end", "a"), 0);
        Send(S("turn-end", "b"), 800);

        Assert.Equal(At(0) + Grace, _tracker.NextDue);
    }

    [Fact]
    public void An_end_while_already_ducked_changes_nothing()
    {
        DuckedAfter(0);

        Assert.Empty(Send(S("turn-end", "b"), 5000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void Under_any_one_session_finishing_ducks_while_another_still_works()
    {
        Send(S("turn-start", "a"), 0);
        Send(S("turn-start", "b"), 100);

        Send(S("turn-end", "a"), 5000);
        IsOnly(CommandKind.Duck, Tick(5000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void Under_any_a_send_in_any_session_restores()
    {
        Send(S("turn-start", "b"), 0);
        DuckedAfter(1000);

        IsOnly(CommandKind.Restore, Send(S("turn-start", "b"), 30_000));
    }

    [Fact]
    public void Locked_the_other_sessions_neither_duck_nor_restore()
    {
        Send(S("turn-start", "a"), 0);
        Send(S("turn-start", "b"), 0);
        Assert.True(_tracker.Lock(Key("a")));

        Assert.Empty(Send(S("turn-end", "b"), 1000));
        Assert.Null(_tracker.NextDue);

        Send(S("turn-end", "a"), 2000);
        IsOnly(CommandKind.Duck, Tick(2000 + TurnTracker.GraceMs));

        Assert.Empty(Send(S("turn-start", "b"), 9000));
        IsOnly(CommandKind.Restore, Send(S("turn-start", "a"), 10_000));
    }

    [Fact]
    public void Locking_to_another_session_while_the_music_is_down_brings_it_back()
    {
        Send(S("turn-start", "b"), 0);
        DuckedAfter(1000);   // session a put it down

        Assert.True(_tracker.Lock(Key("b")));
        IsOnly(CommandKind.Restore, _tracker.LetGoOfOthers("locked"));
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void Locking_to_the_session_that_put_the_music_down_leaves_it_down()
    {
        DuckedAfter(0);

        Assert.True(_tracker.Lock(Key("a")));
        Assert.Empty(_tracker.LetGoOfOthers("locked"));
        Assert.True(_tracker.Ducked);
    }

    [Fact]
    public void Locking_drops_a_duck_still_pending_for_another_session()
    {
        Send(S("turn-start", "b"), 0);
        Send(S("turn-end", "a"), 1000);

        Assert.True(_tracker.Lock(Key("b")));
        Assert.Empty(_tracker.LetGoOfOthers("locked"));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Tick(10_000));
    }

    [Fact]
    public void Only_a_session_that_has_been_heard_from_can_be_locked()
    {
        Assert.False(_tracker.Lock(Key("nobody")));
        Assert.Null(_tracker.LockedTo);
    }

    [Fact]
    public void Waiting_for_approval_ducks_like_a_finished_answer()
    {
        Send(S("turn-start"), 0);
        Assert.Empty(Send(S("waiting"), 3000));

        Assert.Empty(Tick(3000 + TurnTracker.GraceMs));
        IsOnly(CommandKind.Duck, Tick(3000 + TurnTracker.WaitingGraceMs));
        Assert.Equal(SessionPhase.Waiting, Assert.Single(_tracker.Sessions).Phase);
    }

    [Fact]
    public void An_approval_given_while_looking_moves_nothing()
    {
        // The first live prompt, 2026-09-21: approved 4 s after it came. Under the 1.2 s grace
        // the music went down and up again for nothing.
        Send(S("turn-start"), 0);
        Send(S("waiting"), 9700);
        Assert.Empty(Tick(9700 + TurnTracker.GraceMs));
        Assert.Empty(Send(S("resumed"), 9700 + 4000));
        Assert.Null(_tracker.NextDue);
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void An_answer_ending_while_a_prompt_waits_ducks_on_its_own_grace()
    {
        Send(new Signal("claude-code", "waiting", "a"), 0);
        Send(new Signal("claude-code", "turn-end", "b"), 1000);
        Assert.Equal(T0.AddMilliseconds(1000 + TurnTracker.GraceMs), _tracker.NextDue);
        IsOnly(CommandKind.Duck, Tick(1000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void The_tool_running_after_approval_restores()
    {
        Send(S("waiting"), 0);
        Tick(TurnTracker.WaitingGraceMs);

        IsOnly(CommandKind.Restore, Send(S("resumed"), 20_000));
        Assert.Equal(SessionPhase.Working, Assert.Single(_tracker.Sessions).Phase);
    }

    [Fact]
    public void A_tool_call_that_nobody_waited_for_moves_nothing()
    {
        // resumed arrives after every tool call. After a finished answer it must not bring
        // the music back — nobody approved anything, the answer is still waiting to be read.
        DuckedAfter(0);

        Assert.Empty(Send(S("resumed"), 5000));
        Assert.True(_tracker.Ducked);
    }

    [Fact]
    public void Approving_inside_the_grace_cancels_the_duck()
    {
        Send(S("waiting"), 0);

        Assert.Empty(Send(S("resumed"), 400));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void Ending_a_session_counts_as_being_at_the_keyboard()
    {
        DuckedAfter(0);

        IsOnly(CommandKind.Restore, Send(S("session-end"), 5000));
        Assert.Empty(_tracker.Sessions);
    }

    [Fact]
    public void Ending_the_locked_session_releases_the_lock_and_says_so()
    {
        Send(S("turn-start", "a"), 0);
        _tracker.Lock(Key("a"));
        DuckedAfter(1000);

        var commands = Send(S("session-end", "a"), 5000);

        Assert.Null(_tracker.LockedTo);
        Assert.Equal(new[] { CommandKind.Notice, CommandKind.Restore }, commands.Select(c => c.Kind));
    }

    [Fact]
    public void Ending_another_session_while_locked_moves_nothing()
    {
        Send(S("turn-start", "a"), 0);
        Send(S("turn-start", "b"), 0);
        _tracker.Lock(Key("a"));
        DuckedAfter(1000);

        Assert.Empty(Send(S("session-end", "b"), 5000));
        Assert.Equal(Key("a"), _tracker.LockedTo);
        Assert.True(_tracker.Ducked);
    }

    [Fact]
    public void Two_terminals_are_two_sessions()
    {
        Send(S("turn-start", "a", @"C:\work\flow"), 0);
        Send(S("turn-start", "b", @"C:\work\site"), 0);

        Assert.Equal(2, _tracker.Sessions.Count);
    }

    [Fact]
    public void The_folder_is_kept_when_a_later_signal_does_not_carry_it()
    {
        Send(S("turn-start", "a", @"C:\work\flow"), 0);
        Send(S("turn-end", "a"), 1000);

        Assert.Equal(@"C:\work\flow", Assert.Single(_tracker.Sessions).Cwd);
    }

    [Fact]
    public void A_session_silent_for_a_day_is_forgotten_unless_it_is_locked()
    {
        Send(S("turn-start", "old"), 0);
        Send(S("turn-start", "locked"), 0);
        _tracker.Lock(Key("locked"));

        Send(S("turn-start", "new"), TurnTracker.ForgetAfter.TotalMilliseconds + 1);

        Assert.Equal(new[] { Key("locked"), Key("new") }, _tracker.Sessions.Select(s => s.Key).Order());
    }

    [Fact]
    public void The_reason_names_the_session_and_the_event()
    {
        Send(S("turn-end", "a"), 0);

        Assert.Equal("claude-code/a turn-end", Assert.Single(Tick(TurnTracker.GraceMs)).Reason);
    }

    // ---- duckAt: as it arrives. The music goes down as the answer is written to the transcript and comes back on the send.

    private void AsItArrives() => _tracker.DuckAt = DuckAt.AsItArrives;

    [Fact]
    public void As_it_arrives_tool_calls_move_nothing()
    {
        AsItArrives();
        Send(S("turn-start"), 0);

        Assert.Empty(Send(S("resumed"), 3000));
        Assert.Empty(Send(S("resumed"), 9000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void As_it_arrives_the_answer_appearing_ducks_at_once()
    {
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("resumed"), 3000);

        Assert.Empty(Send(S("answer"), 30_000));
        Assert.Equal(At(30_000), _tracker.NextDue);
        IsOnly(CommandKind.Duck, Tick(30_000));
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }

    [Fact]
    public void As_it_arrives_chosen_mid_turn_ducks_on_that_turns_answer()
    {
        Send(S("turn-start"), 0);
        AsItArrives();

        Assert.Empty(Send(S("answer"), 30_000));
        IsOnly(CommandKind.Duck, Tick(30_000));
        Assert.Empty(Send(S("turn-end"), 31_100));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void As_it_arrives_the_end_after_the_answer_moves_nothing()
    {
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("answer"), 30_000);
        Tick(30_000);

        Assert.Empty(Send(S("turn-end"), 31_100));
        Assert.Null(_tracker.NextDue);
        Assert.True(_tracker.Ducked);
    }

    [Fact]
    public void As_it_arrives_the_music_brought_back_by_hand_stays_up_through_the_end()
    {
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("answer"), 30_000);
        Tick(30_000);

        IsOnly(CommandKind.Restore, _tracker.Release("by hand"));
        Assert.Empty(Send(S("turn-end"), 31_100));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void As_it_arrives_an_end_the_transcript_did_not_show_ducks_after_the_grace()
    {
        AsItArrives();
        Send(S("turn-start"), 0);

        Assert.Empty(Send(S("turn-end"), 4000));
        IsOnly(CommandKind.Duck, Tick(4000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void As_it_arrives_the_next_send_restores_and_the_next_answer_ducks_again()
    {
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("answer"), 30_000);
        Tick(30_000);
        Send(S("turn-end"), 31_000);

        IsOnly(CommandKind.Restore, Send(S("turn-start"), 60_000));
        Assert.Empty(Send(S("answer"), 90_000));
        IsOnly(CommandKind.Duck, Tick(90_000));
    }

    [Fact]
    public void As_it_arrives_the_answer_ducks_for_the_session_it_names()
    {
        AsItArrives();
        Send(S("turn-start", "a"), 0);
        Send(S("turn-start", "b"), 5000);

        Send(S("answer", "b"), 30_000);
        Tick(30_000);
        Assert.Equal(Key("b"), _tracker.DuckedFor);
    }

    [Fact]
    public void As_it_arrives_an_answer_that_names_no_session_moves_nothing()
    {
        AsItArrives();
        Send(S("turn-start"), 0);

        Assert.Empty(Send(new Signal(ClaudeCodeHooks.Source, "answer"), 30_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void As_it_arrives_a_second_answer_in_the_same_turn_moves_nothing()
    {
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("answer"), 30_000);
        Tick(30_000);

        IsOnly(CommandKind.Restore, _tracker.Release("by hand"));
        Assert.Empty(Send(S("answer"), 31_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void As_it_arrives_an_answer_for_a_session_not_heard_of_moves_nothing()
    {
        AsItArrives();

        Assert.Empty(Send(S("answer"), 0));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(_tracker.Sessions);
    }

    [Fact]
    public void As_it_arrives_a_session_that_does_not_count_moves_nothing()
    {
        AsItArrives();
        Send(S("turn-start", "a"), 0);
        Send(S("turn-start", "b"), 10);
        Assert.True(_tracker.Lock(Key("a")));

        Assert.Empty(Send(S("answer", "b"), 3000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void When_done_the_answer_appearing_moves_nothing()
    {
        Send(S("turn-start"), 0);

        Assert.Empty(Send(S("answer"), 30_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void When_done_a_tool_call_moves_nothing()
    {
        Send(S("turn-start"), 0);

        Assert.Empty(Send(S("resumed"), 3000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void A_tool_call_from_a_session_not_heard_from_is_one_at_work()
    {
        AsItArrives();

        Assert.Empty(Send(S("resumed"), 0));
        Assert.Equal(SessionPhase.Working, Assert.Single(_tracker.Sessions).Phase);
        Send(S("answer"), 5000);
        IsOnly(CommandKind.Duck, Tick(5000));
    }

    // The Code tab: a session in the cloud is heard only through its stop button, and a local
    // one through its hooks as well, which win (TurnTracker.HookTwin).
    private static Signal Tab(string ev) => new(Sources.ClaudeDesktop, ev, Sources.ClaudeDesktopCode, null);
    private static readonly string TabKey = $"{Sources.ClaudeDesktop}/{Sources.ClaudeDesktopCode}";

    [Fact]
    public void A_cloud_session_in_the_Code_tab_ducks_at_its_end_like_the_chat()
    {
        Assert.Empty(Send(Tab("turn-start"), 0));
        Assert.Empty(Send(Tab("turn-end"), 25_700));
        IsOnly(CommandKind.Duck, Tick(25_700 + TurnTracker.GraceMs));
        Assert.Equal(TabKey, _tracker.DuckedFor);
    }

    [Fact]
    public void A_local_session_heard_by_its_hook_first_is_not_followed_again_through_the_tab()
    {
        Send(S("turn-start"), 0);
        Assert.Empty(Send(Tab("turn-start"), 400));
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == TabKey);

        // The tab's end says nothing; the hook's is the one that ducks.
        Assert.Empty(Send(Tab("turn-end"), 30_000));
        Assert.Null(_tracker.NextDue);
        DuckedAfter(30_100);
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }

    [Fact]
    public void A_local_session_seen_in_the_tab_first_gives_way_when_its_hook_arrives()
    {
        Send(Tab("turn-start"), 0);
        Send(S("turn-start"), 300);
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == TabKey);

        Assert.Empty(Send(Tab("turn-end"), 30_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void A_cloud_turn_well_apart_from_a_local_one_is_followed()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 10_000);
        Assert.Contains(_tracker.Sessions, s => s.Key == TabKey && s.Phase == SessionPhase.Working);

        // And a hook's send long after the tab's is another session, not its twin.
        Send(S("turn-start", "b"), 20_000);
        Assert.Contains(_tracker.Sessions, s => s.Key == TabKey);

        Send(S("turn-end"), 21_000);
        Assert.Empty(Send(Tab("turn-end"), 21_500));
        IsOnly(CommandKind.Duck, Tick(21_000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void After_a_twin_the_tabs_next_cloud_turn_is_followed()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 300);
        Send(S("turn-end"), 29_700);
        Send(Tab("turn-end"), 30_000);

        Send(Tab("turn-start"), 60_000);
        Assert.Contains(_tracker.Sessions, s => s.Key == TabKey && s.Phase == SessionPhase.Working);
    }

    // On the Mac, 2026-10-05, in a local session's turn that ran from 14:13:46 to 14:17:12:
    // the button went at 14:14:36 as the session was left for another view and showed at
    // 14:14:53; it went again at 14:14:58, "Send" in its place while the next message was
    // typed, and showed at 14:15:19 when that was sent. The music went down both times.
    [Fact]
    public void The_tabs_button_going_and_showing_mid_turn_moves_nothing_while_the_hooks_turn_lasts()
    {
        Send(S("turn-start"), 0);
        Assert.Empty(Send(Tab("turn-start"), 100));

        Assert.Empty(Send(Tab("turn-end"), 50_000));
        Assert.Empty(Send(Tab("turn-start"), 67_000));
        Assert.Empty(Send(Tab("turn-end"), 72_000));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Tick(72_000 + TurnTracker.GraceMs));
        Assert.Empty(Send(Tab("turn-start"), 93_000));
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == TabKey);
        Assert.False(_tracker.Ducked);

        // The turn's own end is the hook's, and the button going with it adds nothing.
        Assert.Empty(Send(S("turn-end"), 206_000));
        Assert.Empty(Send(Tab("turn-end"), 206_400));
        IsOnly(CommandKind.Duck, Tick(206_000 + TurnTracker.GraceMs));
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }

    [Fact]
    public void A_message_sent_mid_turn_keeps_the_tab_unheard()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        // Typed while Claude works: the button is "Send", and the send is a hook of its own.
        Assert.Empty(Send(Tab("turn-end"), 40_000));
        Assert.Empty(Send(S("turn-start"), 60_000));
        Assert.Empty(Send(Tab("turn-start"), 60_100));
        Assert.Empty(Send(Tab("turn-end"), 90_000));
        Assert.Empty(Tick(90_000 + TurnTracker.GraceMs));
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void A_local_session_waiting_for_approval_keeps_the_tab_unheard_too()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        Send(S("waiting"), 10_000);
        IsOnly(CommandKind.Duck, Tick(10_000 + TurnTracker.WaitingGraceMs));

        // The button going and showing under the prompt neither ducks again nor restores.
        Assert.Empty(Send(Tab("turn-end"), 20_000));
        Assert.Empty(Send(Tab("turn-start"), 21_000));
        Assert.True(_tracker.Ducked);
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }

    [Fact]
    public void A_cloud_turn_after_the_local_sessions_end_is_followed_though_the_button_went_first()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        // The button's end before the hook's: unheard, and the hook's still to come.
        Assert.Empty(Send(Tab("turn-end"), 30_000));
        Send(S("turn-end"), 30_300);
        IsOnly(CommandKind.Duck, Tick(30_300 + TurnTracker.GraceMs));

        IsOnly(CommandKind.Restore, Send(Tab("turn-start"), 60_000));
        Assert.Empty(Send(Tab("turn-end"), 80_000));
        IsOnly(CommandKind.Duck, Tick(80_000 + TurnTracker.GraceMs));
        Assert.Equal(TabKey, _tracker.DuckedFor);
    }

    [Fact]
    public void A_local_session_that_closes_mid_turn_gives_the_tab_back()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        Send(S("session-end"), 20_000);

        Assert.Empty(Send(Tab("turn-end"), 20_200));
        Send(Tab("turn-start"), 40_000);
        Assert.Contains(_tracker.Sessions, s => s.Key == TabKey && s.Phase == SessionPhase.Working);
    }

    [Fact]
    public void A_local_session_silent_for_over_an_hour_mid_turn_no_longer_holds_the_tab()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        // Killed with its turn open: no hook ever says it ended.
        var later = TurnTracker.TwinHeld.TotalMilliseconds + 1000;
        Assert.Empty(Send(Tab("turn-end"), later));

        Send(Tab("turn-start"), later + 30_000);
        Assert.Contains(_tracker.Sessions, s => s.Key == TabKey && s.Phase == SessionPhase.Working);
        Assert.Empty(Send(Tab("turn-end"), later + 60_000));
        IsOnly(CommandKind.Duck, Tick(later + 60_000 + TurnTracker.GraceMs));
        Assert.Equal(TabKey, _tracker.DuckedFor);
    }

    [Fact]
    public void A_tool_call_keeps_a_long_local_turn_holding_the_tab()
    {
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 100);
        var hour = TurnTracker.TwinHeld.TotalMilliseconds;
        Send(S("resumed"), hour - 60_000);

        Assert.Empty(Send(Tab("turn-end"), hour + 60_000));
        Assert.Empty(Send(Tab("turn-start"), hour + 70_000));
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == TabKey);
    }
    // The ChatGPT app: its Chat mode is heard only through its stop button, and its Work mode
    // through Codex's session files as well, which win.
    private static Signal ChatButton(string ev) => new(CodexRollout.ChatGptSource, ev, Sources.ChatGptWindow, null);
    private static Signal WorkFile(string ev) => new(CodexRollout.ChatGptSource, ev, "01a0e7b0-a727-7311-a6b4-e63d38c661cb", null);
    private static readonly string ChatKey = $"{CodexRollout.ChatGptSource}/{Sources.ChatGptWindow}";

    [Fact]
    public void A_Chat_mode_turn_in_the_ChatGPT_app_ducks_at_the_buttons_end()
    {
        Assert.Empty(Send(ChatButton("turn-start"), 0));
        Assert.Empty(Send(ChatButton("turn-end"), 12_000));
        IsOnly(CommandKind.Duck, Tick(12_000 + TurnTracker.GraceMs));
        Assert.Equal(ChatKey, _tracker.DuckedFor);
    }

    [Fact]
    public void A_Work_mode_turn_is_the_files_and_its_button_is_not_heard_again()
    {
        Send(ChatButton("turn-start"), 0);
        Send(WorkFile("turn-start"), 250);
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == ChatKey);

        Assert.Empty(Send(WorkFile("turn-end"), 90_000));
        IsOnly(CommandKind.Duck, Tick(90_000 + TurnTracker.GraceMs));
        // The button goes seconds later, while the screen still types; it adds nothing.
        Assert.Empty(Send(ChatButton("turn-end"), 97_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void A_Work_mode_file_heard_first_keeps_the_buttons_turn_out()
    {
        Send(WorkFile("turn-start"), 0);
        Assert.Empty(Send(ChatButton("turn-start"), 300));
        Assert.DoesNotContain(_tracker.Sessions, s => s.Key == ChatKey);
        Assert.Empty(Send(ChatButton("turn-end"), 60_000));
        Assert.Null(_tracker.NextDue);
    }

    // ---- while a background task runs: under StayUp, an end that says one is still running is not an end.

    private void StayUp() => _tracker.WhileTasksRun = WhileTasksRun.StayUp;
    private static Signal End(int tasks, string session = "a") => new("claude-code", "turn-end", session, Tasks: tasks);
    private static Signal Started(string session = "a") => new("claude-code", "resumed", session, Tasks: 1);

    [Fact]
    public void An_end_with_a_task_still_running_ducks_as_ever_until_staying_up_is_chosen()
    {
        Send(S("turn-start"), 0);

        Assert.Empty(Send(End(tasks: 1), 5000));
        IsOnly(CommandKind.Duck, Tick(5000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void Staying_up_an_end_with_a_task_still_running_moves_nothing()
    {
        StayUp();
        Send(S("turn-start"), 0);

        Assert.Empty(Send(End(tasks: 1), 5000));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Tick(60_000));
        Assert.False(_tracker.Ducked);
        Assert.Equal(SessionPhase.Working, Assert.Single(_tracker.Sessions).Phase);
    }

    [Fact]
    public void Staying_up_the_end_after_the_task_is_done_ducks()
    {
        StayUp();
        Send(S("turn-start"), 0);
        Send(End(tasks: 1), 5000);

        // The task reports back: Claude Code starts a turn of its own, and ends it with nothing left.
        Assert.Empty(Send(S("turn-start"), 150_000));
        Assert.Empty(Send(End(tasks: 0), 170_000));
        IsOnly(CommandKind.Duck, Tick(170_000 + TurnTracker.GraceMs));
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }

    [Fact]
    public void Staying_up_an_end_that_says_nothing_of_tasks_ducks()
    {
        StayUp();
        Send(S("turn-start"), 0);
        Send(Started(), 2000);

        Assert.Empty(Send(S("turn-end"), 5000));
        IsOnly(CommandKind.Duck, Tick(5000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void Staying_up_a_permission_prompt_still_ducks_while_a_task_runs()
    {
        StayUp();
        Send(S("turn-start"), 0);
        Send(End(tasks: 1), 5000);
        Send(S("turn-start"), 60_000);

        Assert.Empty(Send(S("waiting"), 61_000));
        IsOnly(CommandKind.Duck, Tick(61_000 + TurnTracker.WaitingGraceMs));
    }

    [Fact]
    public void Staying_up_another_sessions_answer_ducks_while_this_one_waits()
    {
        StayUp();
        Send(S("turn-start", "a"), 0);
        Send(End(tasks: 2, "a"), 5000);
        Send(S("turn-start", "b"), 6000);

        Assert.Empty(Send(End(tasks: 0, "b"), 20_000));
        IsOnly(CommandKind.Duck, Tick(20_000 + TurnTracker.GraceMs));
        Assert.Equal(Key("b"), _tracker.DuckedFor);
    }

    [Fact]
    public void Staying_up_chosen_while_the_music_is_down_moves_nothing_until_the_next_send()
    {
        Send(S("turn-start"), 0);
        Send(End(tasks: 1), 5000);
        Tick(5000 + TurnTracker.GraceMs);

        StayUp();

        Assert.True(_tracker.Ducked);
        IsOnly(CommandKind.Restore, Send(S("turn-start"), 60_000));
        Assert.Empty(Send(End(tasks: 1), 70_000));
        Assert.Null(_tracker.NextDue);
    }

    [Fact]
    public void Staying_up_as_it_arrives_the_answer_waits_once_a_tool_call_started_a_task()
    {
        StayUp();
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(Started(), 3000);

        Assert.Empty(Send(S("answer"), 30_000));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Send(End(tasks: 1), 31_000));
        Assert.Null(_tracker.NextDue);
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void Staying_up_as_it_arrives_the_answer_after_the_task_ducks_at_its_end()
    {
        StayUp();
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(Started(), 3000);
        Send(S("answer"), 30_000);
        Send(End(tasks: 1), 31_000);
        Send(S("turn-start"), 150_000);

        // Whether the task that woke it was the last one is not known until the end says so.
        Assert.Empty(Send(S("answer"), 170_000));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Send(End(tasks: 0), 171_000));
        IsOnly(CommandKind.Duck, Tick(171_000 + TurnTracker.GraceMs));
    }

    [Fact]
    public void Staying_up_as_it_arrives_an_answer_that_ducked_comes_back_when_its_end_says_a_task_runs()
    {
        StayUp();
        AsItArrives();
        Send(S("turn-start"), 0);
        Send(S("answer"), 30_000);
        IsOnly(CommandKind.Duck, Tick(30_000));

        IsOnly(CommandKind.Restore, Send(End(tasks: 1), 31_000));
        Assert.False(_tracker.Ducked);
    }

    [Fact]
    public void Staying_up_the_tabs_button_stays_unheard_while_its_local_session_waits_for_a_task()
    {
        StayUp();
        Send(S("turn-start"), 0);
        Send(Tab("turn-start"), 300);

        // The button goes when the turn ends, though the task runs on.
        Assert.Empty(Send(End(tasks: 1), 30_000));
        Assert.Empty(Send(Tab("turn-end"), 30_400));
        Assert.Null(_tracker.NextDue);

        // The task reports back, and the tab shows the button for that turn too.
        Send(S("turn-start"), 150_000);
        Assert.Empty(Send(Tab("turn-start"), 150_300));
        Assert.Empty(Send(Tab("turn-end"), 170_000));
        Assert.Null(_tracker.NextDue);
        Assert.Empty(Send(End(tasks: 0), 170_200));
        IsOnly(CommandKind.Duck, Tick(170_200 + TurnTracker.GraceMs));
        Assert.Equal(Key("a"), _tracker.DuckedFor);
    }
}
