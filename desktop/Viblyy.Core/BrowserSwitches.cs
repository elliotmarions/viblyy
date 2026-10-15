using System.Diagnostics;

namespace Viblyy;

/// <summary>
/// The extension's own switch, as each relay reports it. A relay on the outbox is a link,
/// but an extension switched off in its popup ignores every duck the app sends it, and the
/// window went on saying "Linked" (2026-10-14). Its relay stays connected all the same: the
/// port belongs to the link's switch in the extension's settings, not to this one. So each
/// relay says which way the switch stands, by its process id (<see cref="Signal.Switch"/>),
/// and a relay that is off does not count as a link.
///
/// A relay that exits says nothing, so one that is gone is forgotten when it is next
/// counted. One that never says anything is on: an extension from before this word.
/// </summary>
public sealed class BrowserSwitches(Func<int, bool>? alive = null)
{
    public const string On = "on";
    public const string Off = "off";

    private readonly Func<int, bool> _alive = alive ?? IsAlive;
    private readonly HashSet<int> _off = [];
    private readonly object _gate = new();

    /// <summary>A <see cref="Signal.Switch"/> from a relay; anything else is ignored.</summary>
    public void Observe(Signal s)
    {
        if (s.Event != Signal.Switch || !int.TryParse(s.Session, out var relay)) return;
        lock (_gate)
        {
            if (s.Cwd == Off) _off.Add(relay);
            else _off.Remove(relay);
        }
    }

    /// <summary>How many relays still running have their extension switched off.</summary>
    public int OffCount
    {
        get
        {
            lock (_gate)
            {
                _off.RemoveWhere(relay => !_alive(relay));
                return _off.Count;
            }
        }
    }

    /// <summary>
    /// What the window shows for <paramref name="readers"/> relays on the outbox, of which
    /// <paramref name="off"/> are switched off: linked while one of them is on, and off in
    /// Chrome when every one is off. Neither is "Not linked".
    /// </summary>
    public static (bool Linked, bool Off) Link(int readers, int off) =>
        (readers > off, readers > 0 && off > 0 && readers <= off);

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
