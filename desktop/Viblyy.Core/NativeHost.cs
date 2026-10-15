using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Viblyy;

/// <summary>
/// The browser, through the extension: Chrome's Native Messaging. The extension already
/// knows when an answer starts and ends on claude.ai and the other AI sites — better than
/// anything that could be read from outside the browser, and in background tabs too — so
/// what it decides is passed on here, and the music in other programs moves with the music
/// in its tabs.
///
/// Chrome starts this exe with the extension's origin as its argument, hands it one message
/// on stdin (a little-endian length, then JSON) and waits for one reply. It is a relay, like
/// <c>viblyy signal</c> from a hook: it puts the word on the app's inbox and exits. The tray keeps
/// its own lifetime, which is why this is not the objection the removed WebSocket answered
/// ("the browser owns the process").
///
/// The extension says what it did, not what it saw, and in its own words: <c>duck</c>,
/// <c>restore</c>, <c>release</c>. Its duckAt and its grace have chosen the moment, so the
/// tracker carries the duck out at once — see <see cref="TurnTracker"/>. Browsers' own audio
/// is never ducked by the app (AudioSessionController on Windows leaves it out, and the Mac's
/// players are Spotify and Music only), so nothing is ducked twice.
///
/// And back: the extension can keep a port open (<c>listen</c>), and then this relay stays
/// with it and passes on what the app decided for Claude Desktop and Claude Code, so music
/// playing in a tab follows those too (<see cref="ForExtension"/>).
///
/// The words and the relay are the same on both systems and live here. How the relay reaches
/// the app (<see cref="IRelayTarget"/>) and where Chrome is told to look are each app's own:
/// a named pipe and a registry key on Windows (WindowsNativeHost), a Unix socket and a file
/// per browser on the Mac (MacNativeHost).
/// </summary>
public static class NativeHost
{
    /// <summary>The host's name, as the extension asks for it, and as the registry key and the manifest's file are named.</summary>
    public const string Name = "com.viblyy.desktop";

    public const string Source = Sources.Browser;

    /// <summary>The Chrome Web Store's id: the extension people install.</summary>
    public const string StoreExtensionId = "ckfbbkmfpemaclbkapkmkoofckfdklof";

    /// <summary>
    /// The id an unpacked copy gets from the manifest's <c>key</c> (the store strips the key,
    /// so the two differ). It is the one a build is tried with before the store has the
    /// extension, and nobody who installed from a store has it.
    /// </summary>
    public const string UnpackedExtensionId = "fkfinomohnahlbcnpfaehlhpmelkhdgo";

    public static readonly IReadOnlyList<string> ExtensionIds = [StoreExtensionId, UnpackedExtensionId];

    /// <summary>
    /// More than a word ever needs; Chrome allows 4 GB to a host, and a mistake should not get
    /// that far. The inbox's own limit, since <c>music</c> carries a tab's favicon.
    /// </summary>
    public const int MaxMessage = Signal.MaxLineLength;

    /// <summary>How Chrome starts a host: the calling extension's origin first.</summary>
    public static bool IsLaunch(string[] args) =>
        args.Length > 0 && args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The session a <see cref="Signal.Music"/> word names. It is never a session to the tracker.</summary>
    public const string TabsSession = "tabs";

    /// <summary>More names than a window line holds are dropped; the loudest come first.</summary>
    public const int MaxNames = 3;

    /// <summary>
    /// One message from the extension as the pipe's word. <c>provider</c> is the extension's
    /// id for the AI (claude, chatgpt) and names the session; <c>host</c> is what a person
    /// reads (claude.ai). Null for anything else.
    ///
    /// <c>music</c> says which tabs are playing that the extension may turn down, sent when
    /// that changes, by the names its registry gives them (<c>YouTube</c>), the site's own
    /// name for itself (<c>SVT Play</c>) or their host, never a title or a
    /// URL. It rides in <c>cwd</c>, joined as the window writes a list; none named is nothing
    /// playing in the tabs, and says so with a null. <c>icon</c> is the
    /// first named tab's favicon from Chrome's own cache (<see cref="Signal.Icon"/>).
    /// </summary>
    public static Signal? ToSignal(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Signal.Text(root, "event") == Signal.Music)
                return new Signal(Source, Signal.Music, TabsSession, NamesOf(root), Icon: IconOf(root));
            var ev = Signal.Text(root, "event") switch
            {
                "duck" => "answer",
                "restore" => "turn-start",
                "release" => "session-end",
                _ => null,
            };
            if (ev is null) return null;
            var provider = Signal.Text(root, "provider");
            var host = Signal.Text(root, "host");
            return new Signal(Source, ev, string.IsNullOrWhiteSpace(provider) ? "web" : provider, string.IsNullOrWhiteSpace(host) ? null : host);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NamesOf(JsonElement root)
    {
        if (!root.TryGetProperty("names", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var names = list.EnumerateArray()
            .Where(n => n.ValueKind == JsonValueKind.String)
            .Select(n => n.GetString()!.Trim())
            .Where(n => n.Length is > 0 and <= 40)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxNames)
            .ToList();
        return names.Count == 0 ? null : WindowText.And(names);
    }

    /// <summary>The first named tab's favicon, as Chrome keeps it, when it is an image and small.</summary>
    private static string? IconOf(JsonElement root) =>
        Signal.Text(root, "icon") is { } icon
        && icon.StartsWith("data:image/", StringComparison.Ordinal)
        && icon.Contains(";base64,", StringComparison.Ordinal)
        && icon.Length <= Signal.MaxIcon
            ? icon
            : null;

    public static bool IsPing(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Signal.Text(doc.RootElement, "event") == "ping";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The popup's "Open Viblyy Desktop": the window the settings live in while the two are
    /// linked. Carried out as a second start would, so the app
    /// opens its own window; the relay only rings the bell.
    /// </summary>
    public static bool IsOpen(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Signal.Text(doc.RootElement, "event") == "open";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool IsListen(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Signal.Text(doc.RootElement, "event") == "listen";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The extension's own switch, sent on its port after <c>listen</c> and whenever its
    /// settings are saved: <c>{"event":"switch","on":false}</c>. Null for anything else, and
    /// for a switch without a true or a false.
    /// </summary>
    public static bool? SwitchOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Signal.Text(root, "event") != Signal.Switch) return null;
            return root.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False ? on.GetBoolean() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The switch as the app is told it, with this relay's process id as the session (<see cref="BrowserSwitches"/>).</summary>
    public static Signal SwitchSignal(bool on, int relay) =>
        new(Source, Signal.Switch, relay.ToString(System.Globalization.CultureInfo.InvariantCulture), on ? BrowserSwitches.On : BrowserSwitches.Off);

    /// <summary>
    /// The other way: what the app decided, as the extension is told it. Null for what the
    /// extension must not hear — a notice, and anything the browser caused itself. The
    /// extension already moved its tabs for those, and told again it would answer by telling
    /// the app, which would tell it again.
    ///
    /// <c>from</c> is the source alone (<c>claude-code</c>), never the session: the extension
    /// writes it to its log, and a session id is nothing a person reads.
    ///
    /// A duck carries <paramref name="mode"/> when it is given: what Settings says to do, turn
    /// down or pause, so a tab does what the app was told rather than what the extension's
    /// popup says (2026-09-25 — Pause chosen in the app, and the tab only went down). A
    /// restore needs none: the extension takes back whichever it did.
    /// </summary>
    public static string? ForExtension(TurnCommand command, MusicMode? mode = null)
    {
        var ev = command.Kind switch
        {
            CommandKind.Duck => "duck",
            CommandKind.Restore => "restore",
            _ => null,
        };
        if (ev is null) return null;
        var from = command.Cause is { } cause ? cause[..Math.Max(0, cause.IndexOf('/'))] : "hand";
        if (from == Source) return null;
        from = string.IsNullOrEmpty(from) ? "hand" : from;
        return ev == "duck" && mode is { } chosen
            ? JsonSerializer.Serialize(new { v = Signal.Version, @event = ev, from, mode = Prefs.Word(chosen) })
            : JsonSerializer.Serialize(new { v = Signal.Version, @event = ev, from });
    }

    /// <summary>
    /// What the app is doing, for the extension's popup to show: someone working in Claude Code
    /// who opens the popup should read that the music is following them there, not "No AI tab
    /// is open yet". Sent whenever it changes, and again to each relay as it connects
    /// (the outbox's Publish), so a popup opened at any moment has it.
    ///
    /// The session named is the one the window's own sentence names (<see cref="WindowText.Why"/>):
    /// the one that put the music down, else one working, else the latest. By its surface and
    /// phase only — never the folder or the session id, which the extension has no use for and
    /// which would sit in its storage. A tab in the browser is left out: the extension already
    /// knows its own tabs, and "claude.ai is working · via Viblyy Desktop" would be a detour.
    ///
    /// And the app's Settings, since 2026-09-25: while the two are linked the app is where the
    /// music is set up, and the extension's popup shows these and cannot change them — "What to
    /// do" (<paramref name="mode"/>), "Turn down to" (<paramref name="level"/>, in percent) and
    /// when the music goes down (the view's <see cref="TrackerView.DuckAt"/>), in the
    /// extension's own words. One place to set them, so the tabs and the players never differ.
    /// </summary>
    public static string StateForExtension(TrackerView view, DateTimeOffset now, MusicMode mode = MusicMode.TurnDown, int level = Prefs.DefaultDuckLevel)
    {
        bool Counts(SessionInfo s) => view.LockedTo is null || view.LockedTo == s.Key;
        var who = view.Ducked
            ? view.Sessions.FirstOrDefault(s => s.Key == view.DuckedFor)
            : view.Sessions.FirstOrDefault(s => s.Phase == SessionPhase.Working && Counts(s))
              ?? view.Sessions.FirstOrDefault(Counts);
        if (who?.Source == Source) who = null;

        var phase = who?.Phase switch
        {
            SessionPhase.Working => "working",
            SessionPhase.Waiting => "waiting",
            SessionPhase.Answered => "answered",
            _ => null,
        };
        // Down for a tab in the browser is the extension's own duck, and already on its screen.
        var ducked = view.Ducked && view.DuckedFor?.StartsWith(Source + "/", StringComparison.Ordinal) != true;
        return JsonSerializer.Serialize(new
        {
            v = Signal.Version,
            @event = "state",
            surface = who?.Source,
            phase,
            ducked,
            paused = view.IsPaused(now),
            mode = Prefs.Word(mode),
            level = Prefs.ClampDuckLevel(level),
            duckAt = Prefs.Word(view.DuckAt),
        });
    }

    /// <summary>
    /// A line from the app, checked before it reaches the extension. The outbox admits only
    /// this user, so this is not a defence; it keeps a mistake from travelling further.
    /// </summary>
    public static bool IsForExtension(string line)
    {
        if (line.Length > MaxMessage) return false;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && Signal.Text(doc.RootElement, "event") is "duck" or "restore" or "state";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>What the relay says when the app's outbox closes: the app quit or crashed.</summary>
    public const string Gone = """{"v":1,"event":"gone"}""";

    /// <summary>What the relay says when it reaches the app, so Settings can say it is linked.</summary>
    public const string Connected = """{"v":1,"event":"connected"}""";

    /// <summary>How often the relay looks for an app that is not running.</summary>
    public const int ListenRetryMs = 3000;

    /// <summary>
    /// Until Chrome closes stdin: each message to the app, and a reply saying whether the
    /// app got it. After <c>listen</c> — the extension's open port — the app's decisions come
    /// back the other way too, for as long as the port stays open.
    /// </summary>
    public static int Serve(IRelayTarget app, Stream input, Stream output, int listenRetryMs = ListenRetryMs, int? relay = null)
    {
        var writing = new object();
        // Chrome closing the port closes stdout as well; the loop below then ends on its own.
        void Say(string json) { lock (writing) { try { Write(output, json); } catch (Exception e) when (e is IOException or ObjectDisposedException) { } } }

        var self = relay ?? Environment.ProcessId;
        var switched = new RelaySwitch();
        var listening = false;
        while (Read(input) is { } json)
        {
            // Settings asking whether the app is there, before anything has moved.
            if (IsPing(json))
            {
                Say(app.IsRunning() ? """{"ok":true}""" : """{"ok":false,"error":"not running"}""");
                continue;
            }
            if (IsOpen(json))
            {
                Say(app.Open() ? """{"ok":true}""" : """{"ok":false,"error":"not running"}""");
                continue;
            }
            if (IsListen(json))
            {
                if (!listening)
                {
                    listening = true;
                    // A background thread: when Chrome closes the port, stdin ends, Serve
                    // returns, and the process exits with the thread in it.
                    new Thread(() => Listen(app, Say, listenRetryMs, () => switched.Off ? SwitchSignal(false, self) : null)) { IsBackground = true, Name = "listen" }.Start();
                }
                continue;
            }
            // Kept as well as passed on: an app started later, or started again, hears an off
            // switch when the relay reaches its outbox (Listen).
            if (SwitchOf(json) is { } on)
            {
                switched.Off = !on;
                Say(app.Send(SwitchSignal(on, self)) ? """{"ok":true}""" : """{"ok":false,"error":"not running"}""");
                continue;
            }
            var signal = ToSignal(json);
            var delivered = signal is not null && app.Send(signal);
            Say(delivered ? """{"ok":true}""" : signal is null ? """{"ok":false,"error":"not understood"}""" : """{"ok":false,"error":"not running"}""");
        }
        return 0;
    }

    /// <summary>
    /// The app's outbox, line by line, to the extension. The app not running is the normal
    /// case — it is started later, or quit — so the relay waits for it rather than exiting:
    /// an exited relay closes the extension's port, and the extension would have to be woken
    /// to open it again. When the app goes, the extension hears <see cref="Gone"/>, so a duck
    /// the app decided is not left standing in the tabs.
    /// </summary>
    private static void Listen(IRelayTarget app, Action<string> say, int retryMs, Func<Signal?> offSwitch)
    {
        while (true)
        {
            var connected = false;
            try
            {
                using var reader = app.ConnectOutbox();
                if (reader is not null)
                {
                    connected = true;
                    say(Connected);
                    if (offSwitch() is { } off) app.Send(off);
                    while (reader.ReadLine() is { } line)
                        if (IsForExtension(line)) say(line);
                }
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException) { }

            if (connected) say(Gone);
            Thread.Sleep(retryMs);
        }
    }

    /// <summary>
    /// The file Chrome reads: which exe to start, and for which extensions. Without
    /// <paramref name="unpacked"/> it is the store's extension alone, which is what the app
    /// from the Microsoft Store writes (security review, 2026-10-06: the unpacked id was in
    /// the build people install, where only someone trying a build has a use for it).
    /// </summary>
    public static string HostManifest(string exePath, bool unpacked = true) => JsonSerializer.Serialize(new
    {
        name = Name,
        description = "Viblyy Desktop, for the Viblyy extension",
        path = exePath,
        type = "stdio",
        allowed_origins = ExtensionIds.Where(id => unpacked || id != UnpackedExtensionId)
            .Select(id => $"chrome-extension://{id}/").ToArray(),
    }, new JsonSerializerOptions { WriteIndented = true });

    private static string? Read(Stream input)
    {
        Span<byte> header = stackalloc byte[4];
        if (!Fill(input, header)) return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessage) return null;
        var body = new byte[length];
        return Fill(input, body) ? Encoding.UTF8.GetString(body) : null;
    }

    private static bool Fill(Stream input, Span<byte> buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = input.Read(buffer[read..]);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    private static void Write(Stream output, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        output.Write(header);
        output.Write(body);
        output.Flush();
    }
}

/// <summary>The extension's switch as the relay last heard it, shared with the thread that listens.</summary>
internal sealed class RelaySwitch
{
    public volatile bool Off;
}

/// <summary>
/// How the relay reaches the running app: the one part of <see cref="NativeHost"/> each
/// system does its own way.
/// </summary>
public interface IRelayTarget
{
    /// <summary>Whether the app is there to be told anything, for Settings' Check again.</summary>
    bool IsRunning();

    /// <summary>The popup's "Open Viblyy Desktop": the app opens its own window.</summary>
    bool Open();

    /// <summary>One word to the app's inbox; false when nothing took it.</summary>
    bool Send(Signal signal);

    /// <summary>
    /// The app's outbox, opened for reading, or null when the app is not there. Disposing the
    /// reader closes the connection.
    /// </summary>
    TextReader? ConnectOutbox();
}
