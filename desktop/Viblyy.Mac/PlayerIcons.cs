using System.Diagnostics;
using Avalonia.Media.Imaging;

namespace Viblyy.Mac;

/// <summary>
/// The pictures on the Now page's player card: a player's own app icon, and a tab's favicon as
/// the extension sends it. The Windows Players reads an exe's icon; a Mac app keeps its icon as
/// an .icns file in its bundle, which <c>sips</c> turns into a PNG once, kept beside the log.
/// Anything that fails leaves the card its music note.
/// </summary>
public static class PlayerIcons
{
    private static readonly Dictionary<string, Bitmap?> Made = [];

    /// <summary>The player's icon, or null. Slow the first time (a process and a file); call it off the UI thread.</summary>
    public static Bitmap? Of(Player player)
    {
        lock (Made) if (Made.TryGetValue(player.Process, out var known)) return known;
        var icon = Read(player);
        lock (Made) Made[player.Process] = icon;
        return icon;
    }

    /// <summary>A tab's favicon from its data URL, or null when it is missing or not an image Skia can read.</summary>
    public static Bitmap? FromDataUrl(string? url)
    {
        var at = url?.IndexOf(";base64,", StringComparison.Ordinal) ?? -1;
        if (at < 0) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(url![(at + ";base64,".Length)..]));
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static Bitmap? Read(Player player)
    {
        try
        {
            if (Bundle(player) is not { } app) return null;
            var plist = Path.Combine(app, "Contents", "Info.plist");
            var name = Run("/usr/bin/plutil", "-extract", "CFBundleIconFile", "raw", "-o", "-", plist)?.Trim();
            if (string.IsNullOrEmpty(name)) return null;
            if (!name.EndsWith(".icns", StringComparison.OrdinalIgnoreCase)) name += ".icns";
            var icns = Path.Combine(app, "Contents", "Resources", name);
            if (!File.Exists(icns)) return null;
            var folder = Path.Combine(AppPlatform.DataFolder, "icons");
            Directory.CreateDirectory(folder);
            var png = Path.Combine(folder, player.Process + ".png");
            if (!File.Exists(png) || File.GetLastWriteTimeUtc(png) < File.GetLastWriteTimeUtc(icns))
                Run("/usr/bin/sips", "-s", "format", "png", "-Z", "64", icns, "--out", png);
            return File.Exists(png) ? new Bitmap(png) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>The running player's .app, from its process; else where the app usually is.</summary>
    private static string? Bundle(Player player)
    {
        foreach (var p in Process.GetProcessesByName(player.Process))
        {
            using (p)
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    var at = path?.IndexOf(".app/", StringComparison.Ordinal) ?? -1;
                    if (at > 0) return path![..(at + ".app".Length)];
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        return new[] { $"/Applications/{player.Process}.app", $"/System/Applications/{player.Process}.app" }.FirstOrDefault(Directory.Exists);
    }

    private static string? Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start);
        if (process is null) return null;
        var output = process.StandardOutput.ReadToEnd();
        return process.WaitForExit(5000) && process.ExitCode == 0 ? output : null;
    }
}
