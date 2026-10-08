using System.Diagnostics;
using Viblyy.Audio;

namespace Viblyy.Ui;

/// <summary>
/// Which program the window names as "the music": the loudest of those that were turned
/// down or paused, with its own description and icon read from its exe. A Store app may not let its
/// path be read; then the name comes from its audio session and the icon is a note.
/// </summary>
internal static class Players
{
    public static PlayerInfo? Of(DuckOutcome outcome)
    {
        // In pause mode the music is what was paused, and what went down only had no pause button.
        var source = outcome.Paused.Concat(outcome.Ducked).OrderByDescending(s => s.Peak).FirstOrDefault();
        if (source is null) return null;

        var path = PathOf(source.ProcessId);
        string? description = null;
        Image? icon = null;
        if (path is not null)
        {
            try { description = FileVersionInfo.GetVersionInfo(path).FileDescription; }
            catch (FileNotFoundException) { }
            try { icon = Icon.ExtractAssociatedIcon(path)?.ToBitmap(); }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { }
        }
        return new PlayerInfo(WindowText.PlayerName(description, source.DisplayName, source.ProcessName), icon);
    }

    /// <summary>The name alone, of something playing that nothing has turned down yet.</summary>
    public static string NameOf(AudioSource source)
    {
        string? description = null;
        if (PathOf(source.ProcessId) is { } path)
        {
            try { description = FileVersionInfo.GetVersionInfo(path).FileDescription; }
            catch (FileNotFoundException) { }
        }
        return WindowText.PlayerName(description, source.DisplayName, source.ProcessName);
    }

    /// <summary>
    /// A tab's favicon, as the extension sends it (<see cref="Signal.Icon"/>). Null when it is
    /// missing or not an image GDI+ can read; the card then shows the music note.
    /// </summary>
    public static Image? FromDataUrl(string? url)
    {
        var at = url?.IndexOf(";base64,", StringComparison.Ordinal) ?? -1;
        if (at < 0) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(url![(at + ";base64,".Length)..]));
            using var loaded = Image.FromStream(stream);
            // A copy: an image read from a stream needs the stream for as long as it lives.
            return new Bitmap(loaded);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    private static string? PathOf(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.MainModule?.FileName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
