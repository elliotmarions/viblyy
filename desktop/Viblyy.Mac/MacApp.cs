using System.ComponentModel;
using System.Diagnostics;

namespace Viblyy.Mac;

/// <summary>
/// Another app on the Mac, found among the running processes by where it runs from: its main
/// executable inside its bundle, <c>…/Name.app/Contents/MacOS/Name</c>. The name alone does
/// not tell: Claude Code is a <c>claude</c> too, and an app's own helpers carry its name.
/// </summary>
public static class MacApp
{
    /// <summary>The running app called <paramref name="name"/> and its bundle, or neither. The caller disposes the process.</summary>
    public static (Process? Process, string? Bundle) Find(string name)
    {
        foreach (var candidate in Process.GetProcessesByName(name))
        {
            if (BundleOf(PathOf(candidate), name) is { } bundle) return (candidate, bundle);
            candidate.Dispose();
        }
        return (null, null);
    }

    /// <summary><c>/Applications/Claude.app</c> for <c>/Applications/Claude.app/Contents/MacOS/Claude</c> and the name "Claude"; null for anything else.</summary>
    public static string? BundleOf(string? executable, string name)
    {
        var main = "/Contents/MacOS/" + name;
        return executable is not null && executable.EndsWith(".app" + main, StringComparison.Ordinal)
            ? executable[..^main.Length]
            : null;
    }

    /// <summary>Whether a process runs from inside the bundle: the app, its renderer, its GPU helper.</summary>
    public static bool IsInside(string bundle, string? executable) =>
        executable is not null && executable.StartsWith(bundle + "/", StringComparison.Ordinal);

    public static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { return null; }
    }
}

/// <summary>
/// An app's CPU, one second at a time, as a share of the whole machine: the measure the
/// Windows watchers' numbers are in (<see cref="MinimisedAnswer"/>). Summed over the processes
/// inside its bundle, so a Claude Code working beside Claude Desktop's chat does not count.
/// </summary>
/// <param name="namePrefix">What the app's processes' names begin with: "Claude" for Claude and its helpers.</param>
public sealed class AppCpu(string namePrefix)
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
    private readonly Dictionary<int, bool> _isApp = [];
    private TimeSpan _lastTotal;
    private DateTimeOffset? _lastAt;

    /// <summary>The share since the last sample, once a second has passed; null in between.</summary>
    public double? Sample(string bundle, DateTimeOffset now)
    {
        if (_lastAt is { } last && now - last < Every) return null;

        var total = Total(bundle);
        // Viblyy for Intel on Apple silicon is handed the renderers' ticks as nanoseconds,
        // 42 times low, and puts them right here (Rosetta).
        double? share = _lastAt is { } at
            ? (total - _lastTotal).TotalMilliseconds * Rosetta.CpuScale / (now - at).TotalMilliseconds / Environment.ProcessorCount * 100
            : null;
        _lastTotal = total;
        _lastAt = now;
        return share;
    }

    /// <summary>Not measuring: the next sample starts a fresh second rather than averaging over the gap.</summary>
    public void Pause() => _lastAt = null;

    private TimeSpan Total(string bundle)
    {
        var total = TimeSpan.Zero;
        var alive = new HashSet<int>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!_isApp.TryGetValue(process.Id, out var app))
                    {
                        // The name first: asking every process on the machine for its path
                        // is the expensive part, and it is asked once per process.
                        app = process.ProcessName.StartsWith(namePrefix, StringComparison.Ordinal)
                            && MacApp.IsInside(bundle, MacApp.PathOf(process));
                        _isApp[process.Id] = app;
                    }
                    alive.Add(process.Id);
                    if (app) total += process.TotalProcessorTime;
                }
                catch (InvalidOperationException) { }   // it exited between the list and the read
                catch (Win32Exception) { }
                catch (NotSupportedException) { }
            }
        }

        foreach (var gone in _isApp.Keys.Where(id => !alive.Contains(id)).ToList())
            _isApp.Remove(gone);
        return total;
    }
}
