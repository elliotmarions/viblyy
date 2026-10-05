using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy;

/// <summary>
/// Whether Claude Code has Viblyy's hooks, read from <c>~/.claude/settings.json</c>. The window
/// says "Connected" or offers to copy them.
///
/// Read only; writing is <see cref="ClaudeCodeHooks.Install"/>. It looks for a hook whose
/// command runs <c>signal</c> with Claude Code as the source — not for this exe's path, which
/// changes with every packaged update and is not what makes a hook work.
/// </summary>
public static class HooksStatus
{
    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    public static bool IsInstalled() => IsInstalled(SettingsPath);

    public static bool IsInstalled(string settingsPath)
    {
        try
        {
            return File.Exists(settingsPath) && HasViblyy(File.ReadAllText(settingsPath));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>A settings file that is not valid JSON has no hooks that run, so it has none of ours.</summary>
    public static bool HasViblyy(string settingsJson)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(settingsJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException) { return false; }

        if (root?["hooks"] is not JsonObject hooks) return false;
        foreach (var (_, entries) in hooks)
        {
            if (entries is not JsonArray list) continue;
            foreach (var entry in list)
            {
                if (entry?["hooks"] is not JsonArray commands) continue;
                foreach (var command in commands)
                    if (command?["command"]?.GetValueKind() == JsonValueKind.String &&
                        IsOurs(command["command"]!.GetValue<string>()))
                        return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The program each of Viblyy's hook commands runs, as the file names it. Read by
    /// <see cref="ClaudeCodeHooks.Repair"/>, to see whether it is still there.
    ///
    /// Not the ones written for WSL (<c>--wsl</c>): their path is the one Linux sees, and
    /// asking Windows whether it exists says nothing.
    /// </summary>
    public static IReadOnlyList<string> Programs(string settingsJson, string source = ClaudeCodeHooks.Source)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(settingsJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException) { return []; }

        var programs = new List<string>();
        if (root?["hooks"] is not JsonObject hooks) return programs;
        foreach (var (_, entries) in hooks)
        {
            if (entries is not JsonArray list) continue;
            foreach (var entry in list)
            {
                if (entry?["hooks"] is not JsonArray commands) continue;
                foreach (var command in commands)
                {
                    if (command?["command"]?.GetValueKind() != JsonValueKind.String) continue;
                    var text = command["command"]!.GetValue<string>();
                    if (!IsOurs(text, source) || text.Contains(" --wsl ", StringComparison.Ordinal)) continue;
                    if (ProgramOf(text) is { } program && !programs.Contains(program)) programs.Add(program);
                }
            }
        }
        return programs;
    }

    /// <summary>
    /// What a command runs: the quoted path <see cref="ClaudeCodeHooks.Command"/> writes, or
    /// the first word of one pasted in by hand without the quotes.
    /// </summary>
    private static string? ProgramOf(string command)
    {
        var text = command.TrimStart();
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }
        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : null;
    }

    /// <summary>One of Viblyy's hook commands for <paramref name="source"/>: Claude Code's by default, or Codex's.</summary>
    public static bool IsOurs(string command, string source = ClaudeCodeHooks.Source) =>
        command.Contains(" signal ", StringComparison.Ordinal) &&
        command.Contains($"--source {source}", StringComparison.Ordinal) &&
        command.Contains("viblyy", StringComparison.OrdinalIgnoreCase);
}
