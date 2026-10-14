namespace Viblyy;

/// <summary>
/// The answers Claude Desktop's chat has finished, read from the web app's own cache on disk
/// — the exact end of a minimised answer (D6b, measured 2026-09-21).
///
/// claude.ai keeps its query cache in IndexedDB, and Chromium stores a value that large as a
/// blob file of its own under %APPDATA%\Claude\IndexedDB\https_claude.ai_0.indexeddb.blob.
/// Every save writes a new file and deletes the last. A conversation's messages are in it,
/// and an answer is added only once the server has finished it, with its stop_reason set:
/// 0.4 s after the server's own timestamp, minimised or not, and not at a web search's
/// pause. With the window up, the screen is still typing the answer out at that point (by
/// 20 s in one measured turn), which is why the stop button stays the end there.
///
/// Only the uuid of each answer and whether its stop_reason is set are read. The text is in
/// the same file and is never looked at.
///
/// The format is Chromium's wrapper around a V8-serialised value: ff 11 02, then raw Snappy.
/// A message object is uuid, sender, index, … stop_reason, in that order. It is nobody's
/// published format, so every step that does not look as expected gives up quietly (null),
/// and the CPU is still there behind it.
/// </summary>
public static class ChatCache
{
    public static string Folder => Path.Combine(ClaudeDesktopData.Folder, "IndexedDB", "https_claude.ai_0.indexeddb.blob");

    // On the Mac the same tree is under ~/Library/Application Support, spelled out rather than
    // taken from SpecialFolder, whose macOS answers have moved between .NET versions.
    internal static string AppData => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support")
        : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>The uuids of every finished answer in one cache file, or null if it is not one.</summary>
    public static IReadOnlySet<string>? FinishedAnswers(byte[] file)
    {
        if (file.Length < 4 || file[0] != 0xff || file[1] != 0x11 || file[2] != 0x02) return null;
        var value = Snappy.Decompress(file.AsSpan(3));
        return value is null ? null : FinishedAnswersIn(value);
    }

    private static readonly byte[] Uuid = Key("uuid");
    private static readonly byte[] Sender = Key("sender");
    private static readonly byte[] Assistant = Key("assistant");
    private static readonly byte[] StopReason = Key("stop_reason");

    /// <summary>In a V8-serialised value: every assistant message whose stop_reason is a string.</summary>
    public static IReadOnlySet<string> FinishedAnswersIn(ReadOnlySpan<byte> value)
    {
        var finished = new HashSet<string>();
        var at = 0;
        while (true)
        {
            var sender = value[at..].IndexOf(Sender);
            if (sender < 0) break;
            sender += at;
            at = sender + Sender.Length;

            if (!value[at..].StartsWith(Assistant)) continue;

            // The message's own id: the last "uuid" "<36 chars>" shortly before "sender". An
            // answer has a rowKey between the two ("<uuid>-hub-reply"), a question does not.
            var window = Math.Max(0, sender - 128);
            var key = value[window..sender].LastIndexOf(Uuid);
            if (key < 0) continue;
            var idStart = window + key + Uuid.Length;
            if (idStart + 38 > sender || value[idStart] != (byte)'"' || value[idStart + 1] != 36) continue;
            var id = System.Text.Encoding.ASCII.GetString(value.Slice(idStart + 2, 36));

            // Its stop_reason, before the next message begins.
            var rest = value[at..];
            var next = rest.IndexOf(Sender);
            var scope = next < 0 ? rest : rest[..next];
            var stop = scope.IndexOf(StopReason);
            if (stop < 0) continue;
            var tag = scope.Length > stop + StopReason.Length ? scope[stop + StopReason.Length] : (byte)0;
            if (tag == (byte)'"' || tag == (byte)'c') finished.Add(id);   // one- or two-byte string; null is '0'
        }
        return finished;
    }

    // A one-byte V8 string: '"', its length, its bytes. Every key here is shorter than 128.
    private static byte[] Key(string s) => [(byte)'"', (byte)s.Length, .. System.Text.Encoding.ASCII.GetBytes(s)];
}

/// <summary>Raw Snappy (no framing), as Chromium compresses a large IndexedDB value.</summary>
public static class Snappy
{
    /// <summary>The decompressed bytes, or null if <paramref name="input"/> is not valid Snappy.</summary>
    public static byte[]? Decompress(ReadOnlySpan<byte> input)
    {
        var i = 0;
        if (!Varint(input, ref i, out var length) || length > 256 * 1024 * 1024) return null;
        var output = new byte[length];
        var o = 0;
        while (i < input.Length)
        {
            var tag = input[i++];
            int len, offset;
            switch (tag & 3)
            {
                case 0:
                    len = tag >> 2;
                    if (len >= 60)
                    {
                        var bytes = len - 59;
                        if (i + bytes > input.Length) return null;
                        len = 0;
                        for (var b = 0; b < bytes; b++) len |= input[i + b] << (8 * b);
                        i += bytes;
                    }
                    len += 1;
                    // Taken from what is left, never added to where we are: a length near
                    // int.MaxValue added to i and to o wraps round below zero, passes, and the
                    // Slice below throws (security review, 2026-10-06).
                    if (len < 0 || len > input.Length - i || len > output.Length - o) return null;
                    input.Slice(i, len).CopyTo(output.AsSpan(o));
                    i += len; o += len;
                    continue;
                case 1:
                    if (i >= input.Length) return null;
                    len = ((tag >> 2) & 7) + 4;
                    offset = ((tag >> 5) << 8) | input[i++];
                    break;
                case 2:
                    if (i + 2 > input.Length) return null;
                    len = (tag >> 2) + 1;
                    offset = input[i] | (input[i + 1] << 8);
                    i += 2;
                    break;
                default:
                    if (i + 4 > input.Length) return null;
                    len = (tag >> 2) + 1;
                    offset = input[i] | (input[i + 1] << 8) | (input[i + 2] << 16) | (input[i + 3] << 24);
                    i += 4;
                    break;
            }
            if (offset <= 0 || offset > o || o + len > output.Length) return null;
            // Byte by byte: a copy may overlap its own output.
            for (var k = 0; k < len; k++, o++) output[o] = output[o - offset];
        }
        return o == output.Length ? output : null;
    }

    private static bool Varint(ReadOnlySpan<byte> input, ref int i, out int value)
    {
        value = 0;
        for (var shift = 0; shift < 35 && i < input.Length; shift += 7)
        {
            var b = input[i++];
            value |= (b & 0x7f) << shift;
            if (b < 0x80) return value >= 0;
        }
        return false;
    }
}

/// <summary>
/// Which finished answers are new: the first look is what was already there, and every look
/// after says whether an answer has turned up since. Pure; the files are read elsewhere.
/// </summary>
public sealed class SavedAnswers
{
    private HashSet<string>? _known;

    /// <summary>True when <paramref name="finished"/> holds an answer not seen before.</summary>
    public bool Saw(IReadOnlySet<string> finished)
    {
        if (_known is null)
        {
            _known = [.. finished];
            return false;
        }
        var fresh = false;
        foreach (var id in finished)
            if (_known.Add(id)) fresh = true;
        return fresh;
    }
}
