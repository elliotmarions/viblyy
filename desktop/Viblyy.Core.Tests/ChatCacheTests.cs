using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// D6b: the end of a minimised answer, read from Claude Desktop's chat cache. The bytes here
/// are built by hand in the shape measured on 2026-09-21; no real cache, which holds the
/// person's conversations, is ever a fixture.
/// </summary>
public class ChatCacheTests
{
    private const string Answer1 = "5ba4e234-0000-4000-8000-000000000001";
    private const string Answer2 = "5ba4e234-0000-4000-8000-000000000002";
    private const string Question = "a26d5b36-0000-4000-8000-000000000003";

    // A one-byte V8 string.
    private static byte[] S(string s) => [(byte)'"', (byte)s.Length, .. Encoding.ASCII.GetBytes(s)];

    private static byte[] Message(string id, string sender, byte[] stopReason) =>
    [
        .. S("uuid"), .. S(id),
        .. sender == "assistant" ? [.. S("rowKey"), .. S(id + "-hub-reply")] : Array.Empty<byte>(),
        .. S("sender"), .. S(sender),
        .. S("index"), (byte)'I', 2,
        .. S("content"), .. S("text"), .. S("never read"),
        .. S("stop_reason"), .. stopReason,
        .. S("stop_details"), (byte)'0',
    ];

    private static readonly byte[] Null = [(byte)'0'];

    [Fact]
    public void Finished_answers_are_the_ones_with_a_stop_reason()
    {
        byte[] value =
        [
            0xff, 0x15,
            .. Message(Question, "human", Null),
            .. Message(Answer1, "assistant", S("end_turn")),
            .. Message(Answer2, "assistant", Null),
        ];
        Assert.Equal([Answer1], ChatCache.FinishedAnswersIn(value));
    }

    [Fact]
    public void A_file_not_in_the_format_is_null()
    {
        Assert.Null(ChatCache.FinishedAnswers([0x00, 0x01, 0x02, 0x03]));
        Assert.Null(ChatCache.FinishedAnswers([0xff, 0x11, 0x02, 0x05, 0xff]));
    }

    [Fact]
    public void A_whole_file_is_unwrapped_and_read()
    {
        byte[] value = [.. Message(Answer1, "assistant", S("end_turn"))];
        // Snappy with one literal: the length, then a literal of that many bytes.
        byte[] file = [0xff, 0x11, 0x02, .. Varint(value.Length), .. Literal(value)];
        Assert.Equal([Answer1], ChatCache.FinishedAnswers(file));
    }

    [Fact]
    public void Snappy_copies_may_overlap_their_own_output()
    {
        // "abc", then a copy of six bytes from three back: "abcabcabc".
        byte[] input = [9, 2 << 2, (byte)'a', (byte)'b', (byte)'c', (2 << 2) | 1, 3];
        Assert.Equal("abcabcabc", Encoding.ASCII.GetString(Snappy.Decompress(input)!));
    }

    [Fact]
    public void Snappy_that_does_not_add_up_is_null()
    {
        Assert.Null(Snappy.Decompress([9, 2 << 2, (byte)'a', (byte)'b', (byte)'c']));   // three of nine
        Assert.Null(Snappy.Decompress([3, (2 << 2) | 1, 3]));                             // a copy before anything
    }

    // Found in the security review of 2026-10-06: "a", then a literal that says it is
    // int.MaxValue long (0x7ffffffe in the four bytes after the tag, and one more). Added to
    // where the reader stood it wrapped round below zero, passed the check, and threw.
    [Fact]
    public void Snappy_with_a_length_no_file_can_hold_is_null()
    {
        Assert.Null(Snappy.Decompress([4, 0, (byte)'a', 63 << 2, 0xfe, 0xff, 0xff, 0x7f, (byte)'b']));
    }

    [Fact]
    public void The_first_look_is_what_was_already_there()
    {
        var saved = new SavedAnswers();
        Assert.False(saved.Saw(new HashSet<string> { Answer1 }));
        Assert.False(saved.Saw(new HashSet<string> { Answer1 }));
        Assert.True(saved.Saw(new HashSet<string> { Answer1, Answer2 }));
        Assert.False(saved.Saw(new HashSet<string> { Answer2 }));
    }

    // The folder watched for real, which is what differs between Windows and the Mac: the
    // newest file already there is read at once, and one that lands later as it lands.
    [Fact]
    public void A_file_that_lands_in_the_folder_is_read_as_it_lands()
    {
        static byte[] File(params string[] answers) =>
            [0xff, 0x11, 0x02, .. Wrapped([.. answers.SelectMany(a => Message(a, "assistant", S("end_turn")))])];
        static byte[] Wrapped(byte[] value) => [.. Varint(value.Length), .. Literal(value)];

        var folder = Path.Combine(Path.GetTempPath(), "viblyy-cache-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "1", "00"));
        try
        {
            System.IO.File.WriteAllBytes(Path.Combine(folder, "1", "00", "a1"), File(Answer1));
            using var files = new ChatCacheFiles(_ => { }, folder);
            Assert.Equal([Answer1], files.Next());
            Assert.True(files.Working);
            Assert.Null(files.Next());

            System.IO.File.WriteAllBytes(Path.Combine(folder, "1", "00", "a2"), File(Answer1, Answer2));
            IReadOnlySet<string>? landed = null;
            for (var i = 0; i < 100 && landed is null; i++)
            {
                Thread.Sleep(100);
                landed = files.Next();
            }
            Assert.NotNull(landed);
            Assert.Equal([Answer1, Answer2], landed.Order());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void No_folder_is_said_and_nothing_is_watched()
    {
        var said = new List<string>();
        using var files = new ChatCacheFiles(said.Add, Path.Combine(Path.GetTempPath(), "viblyy-no-such-" + Guid.NewGuid().ToString("N")));
        Assert.False(files.Working);
        Assert.Null(files.Next());
        Assert.Single(said);
    }

    // ------------------------------------------------------------ in the turn

    private static readonly DateTimeOffset T0 = new(2026, 9, 21, 13, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    [Fact]
    public void Minimised_a_saved_answer_is_the_end()
    {
        var turns = new StopButtonTurns();
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(0)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(1)));
        Assert.Equal("turn-end", turns.AnswerSaved());
        Assert.False(turns.InTurn);
    }

    [Fact]
    public void With_the_window_up_the_button_stays_the_end()
    {
        // The screen types the answer out for seconds after it is saved.
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Null(turns.AnswerSaved());
        Assert.True(turns.InTurn);
        Assert.Equal("turn-end", turns.Observe(present: false, minimised: false, At(20)));
    }

    [Fact]
    public void Minimising_after_the_answer_was_saved_ends_the_turn_at_once()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.AnswerSaved();
        Assert.Equal("turn-end", turns.Observe(present: true, minimised: true, At(5)));
    }

    [Fact]
    public void A_saved_answer_outside_a_turn_says_nothing()
    {
        var turns = new StopButtonTurns();
        Assert.Null(turns.AnswerSaved());
        turns.Observe(present: true, minimised: false, At(0));
        turns.Observe(present: false, minimised: false, At(10));
        Assert.Null(turns.AnswerSaved());
    }

    [Fact]
    public void An_answer_saved_in_the_last_turn_does_not_end_the_next()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        turns.AnswerSaved();
        turns.Observe(present: false, minimised: false, At(20));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(30)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(31)));
    }

    // ------------------------------------------------------------ the CPU behind the cache

    // Answer B, 2026-09-21 16:14:53: minimised, one sample a second. The CPU rule ended it at
    // the last of these; the cache saved it 23 s later.
    private static readonly double[] LongAnswerB =
        [1.77, 0.76, 0.51, 0.38, 0.76, 0.25, 0.00, 0.25, 0.00, 0.25, 0.26, 0.00, 0.00, 0.00];

    private static string? Minimised(StopButtonTurns turns, double[] cpu, int from)
    {
        for (var i = 0; i < cpu.Length; i++)
            if (turns.Observe(present: true, minimised: true, At(from + i), cpu[i]) is { } ev) return $"{ev}@{from + i}";
        return null;
    }

    [Fact]
    public void Without_the_cache_a_quiet_three_seconds_is_the_end()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Equal("turn-end@14", Minimised(turns, LongAnswerB, 1));
    }

    [Fact]
    public void With_the_cache_read_the_cpu_does_not_get_there_first()
    {
        var turns = new StopButtonTurns { CacheIsRead = true };
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Null(Minimised(turns, LongAnswerB, 1));
        Assert.Equal("turn-end", turns.AnswerSaved());
    }

    [Fact]
    public void With_the_cache_read_the_cpu_is_still_the_safety_net()
    {
        var turns = new StopButtonTurns { CacheIsRead = true };
        turns.Observe(present: true, minimised: false, At(0));
        Assert.Null(Minimised(turns, LongAnswerB, 1));
        var silence = Enumerable.Repeat(0.0, MinimisedAnswer.QuietBehindCache).ToArray();
        Assert.Equal($"turn-end@{15 + MinimisedAnswer.QuietBehindCache - 4}", Minimised(turns, silence, 15));
    }

    // ------------------------------------------------------------ sent, then minimised

    [Fact]
    public void Sent_then_minimised_before_the_stop_button_is_a_turn()
    {
        // As measured: the send button off at the send, the window minimised before the stop
        // button was seen, and the answer's end from the cache.
        var turns = new StopButtonTurns();
        Assert.Null(turns.Observe(present: false, minimised: false, At(0), sendReady: true));
        Assert.True(turns.Typing);
        Assert.Null(turns.Observe(present: false, minimised: false, At(0.15)));
        Assert.Equal("turn-start", turns.Observe(present: false, minimised: true, At(0.45)));
        Assert.Equal("turn-end", turns.AnswerSaved());
    }

    [Fact]
    public void Text_cleared_and_left_is_not_a_send()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        turns.Observe(present: false, minimised: false, At(0.2));
        // Up for longer than a send takes to show its stop button, then minimised.
        Assert.Null(turns.Observe(present: false, minimised: false, At(1.5)));
        Assert.Null(turns.Observe(present: false, minimised: true, At(2.5)));
        Assert.False(turns.InTurn);
    }

    [Fact]
    public void A_send_whose_stop_button_showed_is_the_usual_turn()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        turns.Observe(present: false, minimised: false, At(0.15));
        Assert.Equal("turn-start", turns.Observe(present: true, minimised: false, At(0.35)));
        Assert.Null(turns.Observe(present: true, minimised: true, At(0.5)));
        Assert.True(turns.InTurn);
    }

    [Fact]
    public void Enter_and_a_minimise_between_two_looks_is_a_send()
    {
        // Measured 2026-09-21: the look at the minimise failed as the tree went away, and the
        // last good one still had text in the box.
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        Assert.Equal("turn-start", turns.Observe(present: false, minimised: true, At(0.45)));
    }

    [Fact]
    public void Text_long_since_looked_at_is_not_a_send()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        Assert.Null(turns.Observe(present: false, minimised: true, At(5)));
        Assert.False(turns.InTurn);
    }

    [Fact]
    public void A_draft_taken_for_a_send_closes_quietly_when_the_window_is_back()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        Assert.Equal("turn-start", turns.Observe(present: false, minimised: true, At(0.3)));
        Assert.Null(turns.Observe(present: false, minimised: false, At(60), sendReady: true));
        Assert.False(turns.InTurn);
    }

    [Fact]
    public void An_empty_box_after_a_restore_is_not_a_send()
    {
        var turns = new StopButtonTurns();
        turns.Observe(present: false, minimised: false, At(0), sendReady: true);
        turns.Observe(present: false, minimised: true, At(1));
        turns.Observe(present: false, minimised: false, At(10));
        Assert.Null(turns.Observe(present: false, minimised: true, At(10.5)));
        Assert.False(turns.InTurn);
    }

    private static byte[] Varint(int n)
    {
        var bytes = new List<byte>();
        while (n >= 0x80) { bytes.Add((byte)(n | 0x80)); n >>= 7; }
        bytes.Add((byte)n);
        return [.. bytes];
    }

    private static byte[] Literal(byte[] data)
    {
        var len = data.Length - 1;
        byte[] tag = len < 60 ? [(byte)(len << 2)] : len < 256 ? [60 << 2, (byte)len] : [61 << 2, (byte)len, (byte)(len >> 8)];
        return [.. tag, .. data];
    }
}
