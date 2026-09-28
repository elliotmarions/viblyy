namespace Viblyy;

/// <summary>
/// Codex in WSL, through Codex's own hooks. On Windows, Codex is followed through its session
/// files (<see cref="CodexWatcher"/>), which needs nothing written anywhere. In WSL those files
/// are in the Linux home, and reading them from Windows starts the distribution and keeps it
/// running (<see cref="Wsl.Root"/>). So there, as for Claude Code in WSL, Codex calls Viblyy.
///
/// Codex's hooks have Claude Code's shape: <c>~/.codex/hooks.json</c> holds
/// <c>{"hooks": {"Event": [{"matcher": …, "hooks": [{"type": "command", "command": …}]}]}}</c>,
/// and each command gets <c>session_id</c>, <c>cwd</c> and <c>transcript_path</c> on stdin
/// (learn.chatgpt.com/docs/hooks, read 2026-09-28). The merge and its rules are
/// <see cref="ClaudeCodeHooks"/>'s. Two differences:
///
/// <list type="bullet">
/// <item><c>Stop</c> runs only when a turn completes. A stop by hand is <c>Interrupt</c>,
/// and it ends the wait too (architecture.md, "A stop is not the end of an answer").</item>
/// <item>Codex runs a hook only once someone has trusted it with <c>/hooks</c>, and again
/// after it changes. The window says so.</item>
/// </list>
///
/// Written 2026-09-28 without a WSL to try it in. Not yet run live.
/// </summary>
public static class CodexHooks
{
    public static readonly IReadOnlyList<(string Hook, string Event, string? Matcher)> Map =
    [
        ("UserPromptSubmit", "turn-start", null),
        ("Stop", "turn-end", null),
        ("Interrupt", "turn-end", null),
        ("PermissionRequest", "waiting", null),
        ("PostToolUse", "resumed", null),
        ("SessionEnd", "session-end", null),
    ];

    public static readonly ClaudeCodeHooks.Flavor Flavor = new("Codex", CodexRollout.CodexSource, Map,
        "Codex is connected. Trust Viblyy's hooks once with /hooks in Codex.",
        "Codex is disconnected. It stops calling Viblyy from its next message.");

    public static ClaudeCodeHooks.Outcome Install(string hooksPath, string exePath, string? wsl = null) =>
        ClaudeCodeHooks.Install(hooksPath, exePath, wsl, Flavor);

    public static ClaudeCodeHooks.Outcome Uninstall(string hooksPath) => ClaudeCodeHooks.Uninstall(hooksPath, Flavor);

    public static string? Merge(string? hooksJson, string exePath, out string? problem, string? wsl = null) =>
        ClaudeCodeHooks.Merge(hooksJson, exePath, out problem, wsl, Flavor);

    public static string? Remove(string hooksJson, out string? problem) => ClaudeCodeHooks.Remove(hooksJson, out problem, Flavor);
}
