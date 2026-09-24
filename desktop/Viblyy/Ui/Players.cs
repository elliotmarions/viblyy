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
