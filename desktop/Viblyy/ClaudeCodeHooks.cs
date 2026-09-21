using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy;

/// <summary>
/// The block for Claude Code's <c>~/.claude/settings.json</c> that makes it a signal source,
/// printed by <c>viblyy hooks</c> with this exe's own path already in it.
///
/// Printed, not installed. Writing into someone's settings means merging with the hooks they
/// already have, and a merge that goes wrong breaks their agent rather than this app. An
/// installer that merges and shows the diff comes once this has been used for real.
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
    /// </summary>
    public static string Command(string exePath, string ev) =>
        $"\"{exePath.Replace('\\', '/')}\" signal {ev} --source {Source}";

    public static string Settings(string exePath)
    {
        var hooks = new JsonObject();
        foreach (var (hook, ev, matcher) in Map)
        {
            var entry = new JsonObject();
            if (matcher is not null) entry["matcher"] = matcher;
            entry["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "command",
                ["command"] = Command(exePath, ev),
            });
            hooks[hook] = new JsonArray(entry);
        }

        return new JsonObject { ["hooks"] = hooks }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
