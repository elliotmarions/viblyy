using System.Diagnostics;

namespace Viblyy.Tests;

/// <summary>
/// The macOS inbox over a real Unix domain socket. Windows has them too (since 10 1803), so
/// these run on both CI runners.
/// </summary>
public sealed class SocketInboxTests : IDisposable
{
    // Short on purpose: a socket's path is limited to about a hundred bytes.
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vb-" + Guid.NewGuid().ToString("N")[..8]);
    private string Socket_ => Path.Combine(_folder, "inbox.sock");

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public async Task A_signal_sent_arrives_whole()
    {
        var got = new TaskCompletionSource<Signal>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var inbox = new SocketInbox(Socket_, s => got.TrySetResult(s));
        var running = inbox.RunAsync(cts.Token);
        await WaitForListener();

        var sent = new Signal("claude-code", "turn-end", "abc", "/Users/me/app", "/Users/me/.claude/t.jsonl");
        Assert.True(SocketSignalClient.TrySend(Socket_, sent));

        Assert.Equal(sent, await got.Task.WaitAsync(cts.Token));
        cts.Cancel();
        await running;
        Assert.False(File.Exists(Socket_));
    }

    [Fact]
    public async Task A_control_word_goes_to_its_own_handler_and_garbage_to_none()
    {
        var words = new List<string>();
        var signals = new List<Signal>();
        var logged = new List<string>();
        var quit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var inbox = new SocketInbox(Socket_, signals.Add, w => { words.Add(w); quit.TrySetResult(); }, logged.Add);
        var running = inbox.RunAsync(cts.Token);
        await WaitForListener();

        Assert.True(SocketSignalClient.TrySendControl(Socket_, "quit"));
        await quit.Task.WaitAsync(cts.Token);

        Assert.Equal(["quit"], words);
        Assert.Empty(signals);
        cts.Cancel();
        await running;
    }

    [Fact]
    public void No_app_is_answered_at_once()
    {
        var clock = Stopwatch.StartNew();
        Assert.False(SocketSignalClient.TrySend(Socket_, new Signal("claude-code", "turn-start")));
        Assert.False(SocketSignalClient.IsListening(Socket_));
        Assert.True(clock.ElapsedMilliseconds < 200, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_socket_left_by_a_crash_is_not_a_running_app()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Socket_, "");

        Assert.False(SocketSignalClient.IsListening(Socket_));
        Assert.False(SocketSignalClient.TrySend(Socket_, new Signal("claude-code", "turn-start")));
    }

    [Theory]
    [InlineData("{\"control\":\"quit\"}", "quit")]
    [InlineData("{\"v\":1,\"source\":\"claude-code\",\"event\":\"turn-end\"}", null)]
    [InlineData("{\"control\":", null)]
    [InlineData("not json", null)]
    public void Only_a_control_line_is_one(string line, string? word) =>
        Assert.Equal(word, SocketInbox.ControlOf(line));

    private async Task WaitForListener()
    {
        for (var i = 0; i < 100 && !SocketSignalClient.IsListening(Socket_); i++) await Task.Delay(20);
    }
}
