using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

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
/// <c>viblyy signal</c> from a hook: it puts the word on the pipe and exits. The tray keeps
/// its own lifetime, which is why this is not the objection the removed WebSocket answered
/// ("the browser owns the process").
///
/// The extension says what it did, not what it saw, and in its own words: <c>duck</c>,
/// <c>restore</c>, <c>release</c>. Its duckAt and its grace have chosen the moment, so the
/// tracker carries the duck out at once — see <see cref="TurnTracker"/>. Browsers' own audio
/// is never ducked from here (<c>AudioSessionController</c>), so nothing is ducked twice.
/// </summary>
public static class NativeHost
{
    /// <summary>The host's name, as the extension asks for it and as the registry key is named.</summary>
    public const string Name = "com.viblyy.desktop";

    public const string Source = "browser";

    /// <summary>
    /// The Chrome Web Store's id, and the id an unpacked copy gets from the manifest's
    /// <c>key</c> (the store strips the key, so the two differ).
    /// </summary>
    public static readonly IReadOnlyList<string> ExtensionIds = ["ckfbbkmfpemaclbkapkmkoofckfdklof", "fkfinomohnahlbcnpfaehlhpmelkhdgo"];

    /// <summary>Chrome's key. Edge and Brave read Chrome's too.</summary>
    public const string ChromeKey = @"Software\Google\Chrome\NativeMessagingHosts\" + Name;

    /// <summary>More than a word ever needs; Chrome allows 4 GB to a host, and a mistake should not get that far.</summary>
    public const int MaxMessage = 4096;

    /// <summary>How Chrome starts a host: the calling extension's origin first.</summary>
    public static bool IsLaunch(string[] args) =>
        args.Length > 0 && args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One message from the extension as the pipe's word. <c>provider</c> is the extension's
    /// id for the AI (claude, chatgpt) and names the session; <c>host</c> is what a person
    /// reads (claude.ai). Null for anything else.
    /// </summary>
    public static Signal? ToSignal(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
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

    /// <summary>Until Chrome closes stdin: each message onto the pipe, and a reply saying whether the app got it.</summary>
    public static int Serve(string pipeName)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        while (Read(input) is { } json)
        {
            // Settings asking whether the app is there, before anything has moved.
            if (IsPing(json))
            {
                Write(output, SignalClient.Exists(pipeName) ? """{"ok":true}""" : """{"ok":false,"error":"not running"}""");
                continue;
            }
            var signal = ToSignal(json);
            var delivered = signal is not null && SignalClient.TrySend(pipeName, signal);
            Write(output, delivered ? """{"ok":true}""" : signal is null ? """{"ok":false,"error":"not understood"}""" : """{"ok":false,"error":"not running"}""");
        }
        return 0;
    }

    /// <summary>
    /// Tells Chrome where the host is: a manifest next to the log, and the key that points at
    /// it. Written at every start, so a moved exe is found again.
    ///
    /// Packaged, three things change. The manifest goes in the package's LocalState, a real
    /// folder Chrome can read (%LOCALAPPDATA%\Viblyy would be redirected into the package).
    /// Chrome is told to start the execution alias, since the package's own folder is named
    /// after the version and moves at every update. And the key is the one the package
    /// excludes from registry virtualization (AppxManifest.xml, Windows 11 and later);
    /// otherwise the write lands in the package's private hive, where Chrome does not look.
    /// On Windows 10 it still does, and the link is simply not there.
    /// </summary>
    public static void Register(string exePath, Action<string> log)
    {
        try
        {
            var folder = Packaged.IsPackaged
                ? Windows.Storage.ApplicationData.Current.LocalFolder.Path
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Viblyy");
            Directory.CreateDirectory(folder);
            var manifest = Path.Combine(folder, Name + ".json");
            var text = HostManifest(Packaged.IsPackaged ? Packaged.AliasPath : exePath);
            if (!File.Exists(manifest) || File.ReadAllText(manifest) != text) File.WriteAllText(manifest, text);
            using var key = Registry.CurrentUser.CreateSubKey(ChromeKey);
            key.SetValue("", manifest, RegistryValueKind.String);
            log($"[viblyy/browser] registered with Chrome: {manifest}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log($"[viblyy/browser] could not register with Chrome: {e.Message}");
        }
    }

    /// <summary>The file Chrome reads: which exe to start, and for which extensions.</summary>
    public static string HostManifest(string exePath) => JsonSerializer.Serialize(new
    {
        name = Name,
        description = "Viblyy Desktop, for the Viblyy extension",
        path = exePath,
        type = "stdio",
        allowed_origins = ExtensionIds.Select(id => $"chrome-extension://{id}/").ToArray(),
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
