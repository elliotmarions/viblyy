using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Viblyy.Mac;

/// <summary>
/// A music app Viblyy can turn down on macOS. There is no per-app volume on macOS to set from
/// outside, as WASAPI gives Windows (docs/architecture.md, "What macOS lacks"), so the first
/// version asks the players themselves over AppleScript: Spotify and Apple Music have a
/// <c>sound volume</c> of their own, 0–100, and a <c>player state</c>. iTunes is Music before
/// macOS 10.15, with the same words. Everything else in a window plays on untouched; music in
/// Chrome is the extension's.
/// </summary>
public sealed record Player(string Name, string Process)
{
    public static readonly IReadOnlyList<Player> All =
    [
        new("Spotify", "Spotify"),
        new("Music", "Music"),
        new("iTunes", "iTunes"),
    ];

    public static Player? Named(string process) => All.FirstOrDefault(p => p.Process == process);
}

/// <summary>What the hands ask of a player. An interface so the hands can be tested without a Mac.</summary>
public interface IPlayerScripts
{
    /// <summary>Asked of the process list, never of the app: a script to an app that is not running would start it.</summary>
    bool IsRunning(Player player);

    /// <summary>Null when the player did not answer — not allowed (Automation), or busy.</summary>
    Task<PlayerState?> ReadAsync(Player player, CancellationToken ct);

    Task<bool> RampAsync(Player player, int from, int to, int ms, CancellationToken ct);
    Task<bool> PauseAsync(Player player, CancellationToken ct);
    Task<bool> PlayAsync(Player player, CancellationToken ct);
}

public sealed record PlayerState(bool Playing, bool Paused, int Volume);

/// <summary>
/// What a player says it is playing, for the window: whether it plays at all, and the title
/// and the artist when it has a track. Shown and forgotten; nothing writes it down.
/// </summary>
public sealed record PlayerTrack(bool Playing, string? Title, string? Artist);

/// <summary>
/// The players over <c>/usr/bin/osascript</c>. The first script to a player makes macOS ask
/// whether Viblyy may control it (Privacy &amp; Security → Automation), in Viblyy's name and with
/// the sentence in Info.plist's <c>NSAppleEventsUsageDescription</c>; a "no" comes back as
/// error -1743 at every later script, which is logged as such rather than as a broken player.
/// </summary>
public sealed class OsascriptPlayers(Action<string> log) : IPlayerScripts
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);

    public bool IsRunning(Player player)
    {
        try
        {
            var found = System.Diagnostics.Process.GetProcessesByName(player.Process);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<PlayerState?> ReadAsync(Player player, CancellationToken ct)
    {
        var output = await RunAsync(player,
            $"tell application \"{player.Name}\" to return (player state as text) & \",\" & (sound volume as text)", ct).ConfigureAwait(false);
        return output is null ? null : Parse(output);
    }

    /// <summary>
    /// What the player is playing, asked while the window shows it. Not one of the hands'
    /// scripts (<see cref="IPlayerScripts"/>): nothing that moves the music depends on it.
    /// </summary>
    public async Task<PlayerTrack?> TrackAsync(Player player, CancellationToken ct)
    {
        var output = await RunAsync(player, TrackScript(player), ct).ConfigureAwait(false);
        return output is null ? null : ParseTrack(output);
    }

    /// <summary>
    /// The state, the title and the artist, a line each. A player with no track at all (Music
    /// before anything was chosen) fails on "current track"; it then answers with its state
    /// alone, which is an answer and not an error to write in the log every three seconds.
    /// </summary>
    public static string TrackScript(Player player) =>
        $"tell application \"{player.Name}\"\ntry\nreturn (player state as text) & linefeed & (name of current track) & linefeed & (artist of current track)\non error\nreturn (player state as text)\nend try\nend tell";

    public static PlayerTrack? ParseTrack(string output)
    {
        var lines = output.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var state = lines[0].Trim();
        if (state.Length == 0) return null;
        var title = lines.Length > 1 ? lines[1].Trim() : "";
        var artist = lines.Length > 2 ? lines[2].Trim() : "";
        return new PlayerTrack(state == "playing", title.Length == 0 ? null : title, artist.Length == 0 ? null : artist);
    }

    public static PlayerState? Parse(string output)
    {
        var parts = output.Trim().Split(',');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume)) return null;
        var state = parts[0].Trim();
        return new PlayerState(state == "playing", state == "paused", Math.Clamp(volume, 0, 100));
    }

    /// <summary>One script for the whole ramp, a volume and a pause per step, so it costs one process and not ten.</summary>
    public async Task<bool> RampAsync(Player player, int from, int to, int ms, CancellationToken ct) =>
        await RunAsync(player, RampScript(player, from, to, ms), ct).ConfigureAwait(false) is not null;

    public static string RampScript(Player player, int from, int to, int ms)
    {
        var steps = Math.Clamp(ms / 100, 1, 12);
        var delay = (ms / 1000.0 / steps).ToString("0.###", CultureInfo.InvariantCulture);
        var script = new StringBuilder($"tell application \"{player.Name}\"\n");
        for (var i = 1; i <= steps; i++)
        {
            var level = (int)Math.Round(from + (to - from) * (double)i / steps);
            script.Append(CultureInfo.InvariantCulture, $"set sound volume to {level}\n");
            if (i < steps) script.Append(CultureInfo.InvariantCulture, $"delay {delay}\n");
        }
        return script.Append("end tell").ToString();
    }

    public async Task<bool> PauseAsync(Player player, CancellationToken ct) =>
        await RunAsync(player, $"tell application \"{player.Name}\" to pause", ct).ConfigureAwait(false) is not null;

    public async Task<bool> PlayAsync(Player player, CancellationToken ct) =>
        await RunAsync(player, $"tell application \"{player.Name}\" to play", ct).ConfigureAwait(false) is not null;

    // Guarded here too: the hands ask IsRunning first, but a player can quit in between, and
    // a tell to a quit app opens it again.
    private async Task<string?> RunAsync(Player player, string script, CancellationToken ct)
    {
        if (!IsRunning(player)) return null;
        var psi = new ProcessStartInfo("/usr/bin/osascript")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(script);

        using var process = new System.Diagnostics.Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            log($"could not run osascript: {e.Message}");
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            log($"{player.Name} did not answer within {Timeout.TotalSeconds:0} s");
            return null;
        }

        if (process.ExitCode == 0) return await output.ConfigureAwait(false);
        var message = (await error.ConfigureAwait(false)).Trim();
        log(message.Contains("-1743", StringComparison.Ordinal)
            ? $"not allowed to control {player.Name}: System Settings → Privacy & Security → Automation → Viblyy"
            : $"{player.Name}: {message}");
        return null;
    }
}
