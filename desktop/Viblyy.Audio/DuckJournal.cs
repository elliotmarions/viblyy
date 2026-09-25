using System.Text.Json;

namespace Viblyy.Audio;

/// <summary>
/// One duck as it stands, written down so that the next start can undo what a crash left.
///
/// <see cref="Session"/> is the audio session's identifier — the device and the exe's path —
/// and not the process id, because the id is gone with the process and the identifier is
/// what Windows keeps the app's volume under. That is the whole problem this exists for:
/// Windows remembers a program's volume between runs, so music we held at 15 % when Viblyy
/// died, or the machine lost power, comes back at 15 % the next time the player starts, and
/// nothing in memory is left to say it was ours.
/// </summary>
public sealed record DuckRecord(string Session, string Process, float Before, float Target, DateTimeOffset At);

/// <summary>What the next start does with a duck the last run left standing.</summary>
public enum RecoveryVerdict
{
    /// <summary>The session is where we left it: put it back.</summary>
    Restore,

    /// <summary>Not ours to touch any more: someone moved it, or the record is too old.</summary>
    Drop,

    /// <summary>The player is not running yet: ask again when it plays.</summary>
    Wait,
}

/// <summary>
/// The rule for a duck found on disk, kept apart from the audio so it can be tested.
///
/// Rule 1 holds across the restart as it does within a run: we only undo a level we can
/// tell is still ours. If the session is anywhere but where we left it, a hand moved it,
/// or Windows did not keep it, and either way the volume is no longer our number.
/// </summary>
public static class Recovery
{
    /// <summary>The same tolerance as a live restore: the volume goes over COM and does not come back exactly.</summary>
    public const float Epsilon = 0.02f;

    /// <summary>
    /// How long a record waits for its player. A month: a player opened once a week still
    /// gets its volume back, and a record that old about one that never returns is dropped.
    /// </summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    public static RecoveryVerdict Judge(DuckRecord record, float? now, DateTimeOffset at)
    {
        if (at - record.At > Keep) return RecoveryVerdict.Drop;
        if (now is null) return RecoveryVerdict.Wait;
        return Math.Abs(now.Value - record.Target) <= Epsilon ? RecoveryVerdict.Restore : RecoveryVerdict.Drop;
    }

    /// <summary>
    /// An identifier worth writing down. <c>?</c> is what a failed read gives
    /// (<see cref="AudioSessionController"/>'s <c>Safe</c>), and an empty one names nothing.
    /// </summary>
    public static bool Usable(string? session) => !string.IsNullOrWhiteSpace(session) && session != "?";
}

/// <summary>
/// The ducks standing now, in a file. Rewritten whole at every change — there are only ever
/// a handful — through a temporary file and a move, so a crash halfway leaves the previous
/// list and never half of one. Deleted when nothing stands, so a clean run leaves nothing.
///
/// Never throws: a disk that refuses costs the recovery, not the music.
/// </summary>
public sealed class DuckJournal(string path, Action<string>? log = null)
{
    private readonly object _gate = new();
    private readonly Action<string> _log = log ?? (_ => { });

    public string FilePath => path;

    public IReadOnlyList<DuckRecord> Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(path)) return [];
                var records = JsonSerializer.Deserialize<List<DuckRecord>>(File.ReadAllText(path));
                return records?.Where(r => r is not null && Recovery.Usable(r.Session)).ToList() ?? [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // A file that cannot be read is a file with nothing in it we can trust.
                _log($"could not read the duck journal: {e.Message}");
                return [];
            }
        }
    }

    public void Save(IReadOnlyCollection<DuckRecord> records)
    {
        lock (_gate)
        {
            try
            {
                if (records.Count == 0)
                {
                    if (File.Exists(path)) File.Delete(path);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(records));
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log($"could not write the duck journal: {e.Message}");
            }
        }
    }
}
