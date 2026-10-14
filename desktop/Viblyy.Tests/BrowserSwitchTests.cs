using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// The extension's own switch: linked and switched off in its popup is not "Linked"
/// (2026-10-14, the window said Linked while the extension ignored every duck).
/// </summary>
public class BrowserSwitchTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData("""{"v":1,"event":"switch","on":false}""", false)]
    [InlineData("""{"v":1,"event":"switch","on":true}""", true)]
    public void The_switch_is_read_from_the_port(string json, bool on) =>
        Assert.Equal(on, NativeHost.SwitchOf(json));

    [Theory]
    [InlineData("""{"v":1,"event":"switch"}""")]
    [InlineData("""{"v":1,"event":"switch","on":"off"}""")]
    [InlineData("""{"v":1,"event":"listen"}""")]
    [InlineData("not json")]
    public void Anything_else_is_no_switch(string json) =>
        Assert.Null(NativeHost.SwitchOf(json));

    [Fact]
    public void The_switch_passes_the_inbox_door()
    {
        var line = NativeHost.SwitchSignal(false, 4242).ToLine();
        Assert.True(Signal.TryParse(line, out var signal, out var error), error);
        Assert.Equal(new Signal(Sources.Browser, Signal.Switch, "4242", BrowserSwitches.Off), signal);
    }

    [Fact]
    public void A_relay_switched_off_is_no_link()
    {
        var switches = new BrowserSwitches(alive: _ => true);
        switches.Observe(NativeHost.SwitchSignal(false, 1));
        Assert.Equal(1, switches.OffCount);
        Assert.Equal((false, true), BrowserSwitches.Link(readers: 1, switches.OffCount));

        switches.Observe(NativeHost.SwitchSignal(true, 1));
        Assert.Equal(0, switches.OffCount);
        Assert.Equal((true, false), BrowserSwitches.Link(readers: 1, switches.OffCount));
    }

    [Fact]
    public void One_profile_on_is_linked_beside_one_off()
    {
        var switches = new BrowserSwitches(alive: _ => true);
        switches.Observe(NativeHost.SwitchSignal(false, 1));
        Assert.Equal((true, false), BrowserSwitches.Link(readers: 2, switches.OffCount));
    }

    [Fact]
    public void No_relay_is_not_linked_and_not_off() =>
        Assert.Equal((false, false), BrowserSwitches.Link(readers: 0, off: 0));

    [Fact]
    public void A_relay_that_exited_is_forgotten()
    {
        var running = true;
        var switches = new BrowserSwitches(alive: _ => running);
        switches.Observe(NativeHost.SwitchSignal(false, 7));
        Assert.Equal(1, switches.OffCount);
        running = false;
        Assert.Equal(0, switches.OffCount);
    }

    [Fact]
    public void Only_the_switch_is_observed()
    {
        var switches = new BrowserSwitches(alive: _ => true);
        switches.Observe(new Signal(Sources.Browser, Signal.Music, "7", BrowserSwitches.Off));
        switches.Observe(new Signal(Sources.Browser, Signal.Switch, "not a pid", BrowserSwitches.Off));
        Assert.Equal(0, switches.OffCount);
    }

    [Fact]
    public void The_relay_passes_the_switch_on_and_says_it_again_when_it_reaches_the_app()
    {
        var app = new FakeApp(offsBeforeDone: 2);
        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"switch","on":false}""");
        Frame(input, """{"v":1,"event":"listen"}""");
        input.Position = 0;

        // The listening thread goes on writing after Serve returns; nothing here reads it.
        Assert.Equal(0, NativeHost.Serve(app, input, Stream.Null, listenRetryMs: 20, relay: 99));
        Assert.True(app.Done.Wait(Patience));
        Assert.All(app.Sent, s => Assert.Equal(NativeHost.SwitchSignal(false, 99), s));
    }

    [Fact]
    public void The_extension_hears_that_the_app_took_the_switch()
    {
        var app = new FakeApp(offsBeforeDone: 1);
        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"switch","on":true}""");
        input.Position = 0;
        using var output = new MemoryStream();

        Assert.Equal(0, NativeHost.Serve(app, input, output, relay: 99));
        Assert.Equal([NativeHost.SwitchSignal(true, 99)], app.Sent);
        output.Position = 0;
        Assert.Equal("""{"ok":true}""", Unframe(output));
    }

    [Fact]
    public void A_relay_switched_on_says_nothing_when_it_reaches_the_app()
    {
        var app = new FakeApp(offsBeforeDone: 1);
        using var input = new MemoryStream();
        Frame(input, """{"v":1,"event":"listen"}""");
        input.Position = 0;

        Assert.Equal(0, NativeHost.Serve(app, input, Stream.Null, listenRetryMs: 20, relay: 99));
        Assert.True(app.Connected.Wait(Patience));
        Thread.Sleep(100);   // a few more reconnects, at 20 ms each
        Assert.Empty(app.Sent);
    }

    private sealed class FakeApp(int offsBeforeDone) : IRelayTarget
    {
        private readonly object _gate = new();
        private readonly List<Signal> _sent = [];
        public readonly ManualResetEventSlim Done = new();
        public readonly ManualResetEventSlim Connected = new();

        public IReadOnlyList<Signal> Sent { get { lock (_gate) return [.. _sent]; } }

        public bool IsRunning() => true;
        public bool Open() => true;

        public bool Send(Signal signal)
        {
            lock (_gate)
            {
                _sent.Add(signal);
                if (_sent.Count >= offsBeforeDone) Done.Set();
            }
            return true;
        }

        // An outbox that closes at once: the relay says Gone, waits, and reaches it again.
        public TextReader? ConnectOutbox()
        {
            Connected.Set();
            return new StringReader("");
        }
    }

    private static void Frame(Stream to, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        to.Write(BitConverter.GetBytes(body.Length));
        to.Write(body);
    }

    private static string Unframe(Stream from)
    {
        var header = new byte[4];
        from.ReadExactly(header);
        var body = new byte[BitConverter.ToInt32(header)];
        from.ReadExactly(body);
        return Encoding.UTF8.GetString(body);
    }
}
