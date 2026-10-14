using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy;

/// <summary>
/// The block for Claude Code's <c>~/.claude/settings.json</c> that makes it a signal source,
/// printed by <c>viblyy hooks</c> with this exe's own path already in it, and written into the
/// file by "Connect Claude Code" in the window (<see cref="Install"/>).
///
/// Printed only, at first: a merge that goes wrong breaks someone's agent rather than this
/// app. It has been used for real since (2026-09-24), and pasting JSON by hand was the step a
/// new person got stuck on, so the window now does it — with the rules in <see cref="Merge"/>.
/// </summary>
public static class ClaudeCodeHooks
{
    public const string Source = "claude-code";

    /// <summary>
    /// Hook event → the word it becomes, and the matcher if the hook needs one. The reasons
    /// for each are in docs/desktop.md: the turn, the permission prompt, and the lock.
    /// </summary>
    public static readonly IReadOnlyList<(string Hook, string Event, string? Matcher)> Map =
    [
        ("UserPromptSubmit", "turn-start", null),
        ("Stop", "turn-end", null),
        // The permission dialog, the moment it shows. Measured 2026-09-21 in Claude Desktop's
        // Code tab: the Notification below came 6.4 s after the dialog, and not at all for
        // one approved within 15 s with the window focused. The hook prints nothing, so the
        // dialog goes on as usual.
        ("PermissionRequest", "waiting", null),
        // Kept behind it, in case a surface runs one and not the other; a second waiting
        // inside the grace changes nothing. Only the prompt for approval: the idle
        // notification follows a Stop that has already ducked. Verified live 2026-09-21.
        ("Notification", "waiting", "permission_prompt"),
        ("PostToolUse", "resumed", null),
        ("SessionEnd", "session-end", null),
    ];

    /// <summary>
    /// The command line for one hook. The path is written with forward slashes and in double
    /// quotes: on Windows, Claude Code may run hooks through Git Bash, where a backslash
    /// is an escape and <c>C:\Tools\viblyy.exe</c> arrives as <c>C:Toolsviblyy.exe</c>. Forward
    /// slashes work in Bash, cmd and PowerShell alike, and the quotes carry a path with spaces.
    ///
    /// In WSL (<paramref name="wsl"/> is the distribution) the path is already the one Linux
    /// sees, and <c>--wsl</c> tells the app which distribution the transcript's path is in.
    /// <c>|| true</c>, because a Linux shell says "not found" for an exe that is gone and Claude
    /// Code would show that after every message: Windows' own uninstall cannot reach these.
    /// </summary>
    public static string Command(string exePath, string ev, string? wsl = null, string source = Source) => wsl is null
        ? $"\"{exePath.Replace('\\', '/')}\" signal {ev} --source {source}"
        : $"\"{exePath}\" signal {ev} --source {source} --wsl \"{wsl}\" || true";

    private static readonly char[] NotBetweenQuotes = ['`', '"'];

    /// <summary>
    /// Whether a path can stand between the command's double quotes. Bash still runs what a
    /// <c>$(…)</c> or a pair of backticks holds there, so a folder named that way would be a
    /// command run by every hook, and a quote ends the quotes. Windows allows the first two
    /// in a folder's name. Found in the security review of 2026-10-06; such a path gets no
    /// hooks (<see cref="Merge"/>).
    ///
    /// A <c>$</c> alone is let through. Bash reads <c>$name</c> as a variable, which runs
    /// nothing; and an archive program's temporary folder has one (<c>Rar$EXa…</c>), which is
    /// where the hooks found on 2026-10-02 had been written from (<see cref="Repair"/>).
    /// </summary>
    public static bool CanBeQuoted(string path) =>
        path.IndexOfAny(NotBetweenQuotes) < 0 && !path.Contains("$(", StringComparison.Ordinal);

    /// <summary>Quotes as quotes and letters as letters: the file is one a person opens.</summary>
    private static readonly JsonSerializerOptions Written = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Settings(string exePath)
    {
        var hooks = new JsonObject();
        foreach (var (hook, ev, matcher) in Map) hooks[hook] = new JsonArray(Entry(exePath, ev, matcher));

        return new JsonObject { ["hooks"] = hooks }.ToJsonString(Written);
    }

    private static JsonObject Entry(string exePath, string ev, string? matcher, string? wsl = null, string source = Source)
    {
        var entry = new JsonObject();
        if (matcher is not null) entry["matcher"] = matcher;
        entry["hooks"] = new JsonArray(new JsonObject
        {
            ["type"] = "command",
            ["command"] = Command(exePath, ev, wsl, source),
        });
        return entry;
    }

    /// <summary>What the window says when it has connected Claude Code, or why it did not.</summary>
    public sealed record Outcome(bool Ok, string Message);

    /// <summary>
    /// Whose hooks: Claude Code's in <c>~/.claude/settings.json</c>, or Codex's in
    /// <c>~/.codex/hooks.json</c> (<see cref="CodexHooks"/>), which has the same shape. The
    /// merge, the take-out and their rules are the same for both; only the events, the source
    /// and the words differ.
    /// </summary>
    public sealed record Flavor(
        string Name,
        string Source,
        IReadOnlyList<(string Hook, string Event, string? Matcher)> Map,
        string Connected,
        string Disconnected);

    public static readonly Flavor Claude = new("Claude Code", Source, Map,
        "Claude Code is connected. It picks the hooks up from its next message.",
        "Claude Code is disconnected. It stops calling Viblyy from its next message.");

    /// <summary>
    /// Viblyy's six hooks written into the settings file, with a copy of the file as it was
    /// kept beside it (<c>settings.json.before-viblyy</c>, the first time only, so a second
    /// connect never overwrites the person's own version with one that already has ours).
    /// Written to a temporary file and moved over, so a crash halfway leaves the old file.
    /// </summary>
    public static Outcome Install(string settingsPath, string exePath, string? wsl = null, Flavor? flavor = null)
    {
        var f = flavor ?? Claude;
        try
        {
            var before = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
            var merged = Merge(before, exePath, out var problem, wsl, f);
            if (merged is null) return new Outcome(false, problem ?? $"Viblyy could not read {f.Name}'s settings.");

            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            var backup = settingsPath + ".before-viblyy";
            if (before is not null && !File.Exists(backup)) File.Copy(settingsPath, backup);
            var temporary = settingsPath + ".viblyy.tmp";
            File.WriteAllText(temporary, merged);
            File.Move(temporary, settingsPath, overwrite: true);
            return new Outcome(true, f.Connected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Outcome(false, $"Viblyy could not write {f.Name}'s settings: {e.Message}");
        }
    }

    /*
      HOOKS THAT RUN AN EXE THAT IS GONE, since 2026-10-02. Found on Elliot's PC: the hooks
      had been written on 2026-09-27 by a viblyy.exe started from inside an archive, so they
      named a folder under %TEMP% that was deleted the same evening. For five days no hook
      reached the app, Claude Code said nothing about it, and the window said "Connected",
      which only asks whether a hook of ours is in the file (HooksStatus.IsInstalled). It
      showed as an answer that finished with Claude Desktop minimised and the music left up:
      the Code tab's stop button cannot be read then, and the hooks were the other way.

      So the app looks at its start, and points hooks whose exe is gone at itself. Only then:
      hooks that run another viblyy.exe that is still there work, since any of them reaches
      the app that is running, and they are somebody's choice.
    */

    /// <summary>
    /// Viblyy's hooks in <paramref name="settingsPath"/> pointed at <paramref name="exePath"/>
    /// when one of them runs a program that is not there, with <paramref name="gone"/> as the
    /// one that was missing. Null when there was nothing to mend: no file, no hooks of ours,
    /// or every one of them runs something that exists.
    /// </summary>
    public static Outcome? Repair(string settingsPath, string exePath, out string? gone, Func<string, bool>? exists = null)
    {
        gone = null;
        exists ??= File.Exists;
        try
        {
            if (!File.Exists(settingsPath)) return null;
            // One that already names this exe is never called gone, whatever the file system
            // says of it: writing the same line again at every start would mend nothing.
            var here = exePath.Replace('\\', '/');
            gone = HooksStatus.Programs(File.ReadAllText(settingsPath)).FirstOrDefault(program =>
                !string.Equals(program.Replace('\\', '/'), here, StringComparison.OrdinalIgnoreCase) && !exists(program));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return gone is null ? null : Install(settingsPath, exePath);
    }

    /// <summary>
    /// The settings file with Viblyy's hooks in it, or null with the reason when it will not
    /// be touched. The rules, each because the file is someone else's:
    ///
    /// <list type="bullet">
    /// <item>Everything that is there stays, in its order: other settings, other hooks, and
    /// other commands under the same event.</item>
    /// <item>Viblyy's own commands are taken out before they are put in, so connecting again
    /// after the exe has moved points them at the new place instead of adding a second set.</item>
    /// <item>A file that is not plain JSON is left alone. With comments or trailing commas it
    /// could be read, but written back they would be gone — and Claude Code may not read it
    /// either way. The person is told, and "Copy the hooks" still works.</item>
    /// <item>A path a shell would read as more than a path is never written
    /// (<see cref="CanBeQuoted"/>).</item>
    /// </list>
    /// </summary>
    public static string? Merge(string? settingsJson, string exePath, out string? problem, string? wsl = null, Flavor? flavor = null)
    {
        var f = flavor ?? Claude;
        problem = null;
        if (!CanBeQuoted(exePath) || (wsl is not null && !CanBeQuoted(wsl)))
        {
            problem = $"Viblyy is in a folder whose name holds a $(, a ` or a \", and a hook cannot be written for that. Move Viblyy to another folder, then connect {f.Name} again.";
            return null;
        }
        JsonObject root;
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            root = new JsonObject();
        }
        else
        {
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(settingsJson); }
            catch (JsonException)
            {
                problem = $"{f.Name}'s settings file is not plain JSON, so Viblyy left it alone. Copy the hooks and add them by hand.";
                return null;
            }
            if (parsed is not JsonObject found)
            {
                problem = $"{f.Name}'s settings file does not hold an object, so Viblyy left it alone.";
                return null;
            }
            root = found;
        }

        root["hooks"] ??= new JsonObject();
        if (root["hooks"] is not JsonObject hooks)
        {
            problem = $"\"hooks\" in {f.Name}'s settings is not an object, so Viblyy left the file alone.";
            return null;
        }

        foreach (var (hook, ev, matcher) in f.Map)
        {
            hooks[hook] ??= new JsonArray();
            if (hooks[hook] is not JsonArray list)
            {
                problem = $"\"{hook}\" in {f.Name}'s settings is not a list, so Viblyy left the file alone.";
                return null;
            }
            TakeOutOurs(list, f.Source);
            list.Add(Entry(exePath, ev, matcher, wsl, f.Source));
        }

        return root.ToJsonString(Written) + Environment.NewLine;
    }

    /// <summary>
    /// Viblyy's commands out of one event's entries, and an entry that held only those with
    /// them. How many commands went.
    /// </summary>
    private static int TakeOutOurs(JsonArray entries, string source)
    {
        var taken = 0;
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i]?["hooks"] is not JsonArray commands) continue;
            var had = commands.Count;
            for (var j = commands.Count - 1; j >= 0; j--)
                if (commands[j]?["command"] is JsonValue v && v.TryGetValue<string>(out var text) && HooksStatus.IsOurs(text, source))
                {
                    commands.RemoveAt(j);
                    taken++;
                }
            if (had > 0 && commands.Count == 0) entries.RemoveAt(i);
        }
        return taken;
    }

    /*
      DISCONNECTING, since 2026-09-25. Found in the launch review: an uninstall cannot reach
      Claude Code's settings — a Store package runs no code on its way out — so the hooks
      stayed, calling an exe that was gone, on every message. "Disconnect" in Settings takes
      them out while Viblyy is still there to do it, and the privacy policy says to use it
      before uninstalling.
    */

    /// <summary>
    /// Viblyy's hooks taken out of the settings file, and nothing else touched: the same
    /// temporary file and move as <see cref="Install"/>. A file with none of ours is left as
    /// it is and said so.
    /// </summary>
    public static Outcome Uninstall(string settingsPath, Flavor? flavor = null)
    {
        var f = flavor ?? Claude;
        try
        {
            if (!File.Exists(settingsPath)) return new Outcome(true, $"{f.Name} has no Viblyy hooks to take out.");
            var before = File.ReadAllText(settingsPath);
            var after = Remove(before, out var problem, f);
            if (after is null) return new Outcome(false, problem ?? $"Viblyy could not read {f.Name}'s settings.");
            if (after == before) return new Outcome(true, $"{f.Name} has no Viblyy hooks to take out.");

            var temporary = settingsPath + ".viblyy.tmp";
            File.WriteAllText(temporary, after);
            File.Move(temporary, settingsPath, overwrite: true);
            return new Outcome(true, f.Disconnected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Outcome(false, $"Viblyy could not write {f.Name}'s settings: {e.Message}");
        }
    }

    /// <summary>
    /// The settings file without Viblyy's hooks, or null with the reason when it will not be
    /// touched. The rules of <see cref="Merge"/>, the other way round:
    ///
    /// <list type="bullet">
    /// <item>Only Viblyy's own commands go, under any event — an older Viblyy may have used
    /// one the map no longer has. Everything else stays, in its order.</item>
    /// <item>An event, or <c>hooks</c> itself, is taken out only when Viblyy's removal emptied
    /// it. One that was already empty was someone's choice.</item>
    /// <item>A file that is not plain JSON is left alone, as for connecting.</item>
    /// <item>A file with none of ours comes back exactly as it was, not rewritten.</item>
    /// </list>
    /// </summary>
    public static string? Remove(string settingsJson, out string? problem, Flavor? flavor = null)
    {
        var f = flavor ?? Claude;
        problem = null;
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(settingsJson); }
        catch (JsonException)
        {
            problem = $"{f.Name}'s settings file is not plain JSON, so Viblyy left it alone. Take out the lines that run viblyy by hand.";
            return null;
        }
        if (parsed is not JsonObject root || root["hooks"] is not JsonObject hooks) return settingsJson;

        var taken = 0;
        foreach (var hook in hooks.Select(p => p.Key).ToList())
        {
            if (hooks[hook] is not JsonArray list || list.Count == 0) continue;
            var ours = TakeOutOurs(list, f.Source);
            taken += ours;
            if (ours > 0 && list.Count == 0) hooks.Remove(hook);
        }
        if (taken == 0) return settingsJson;
        if (hooks.Count == 0) root.Remove("hooks");

        return root.ToJsonString(Written) + Environment.NewLine;
    }
}
