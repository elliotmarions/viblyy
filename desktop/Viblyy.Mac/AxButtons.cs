namespace Viblyy.Mac;

/// <summary>What one look at Claude Desktop's windows found: the chat's two buttons and the Code tab's two.</summary>
/// <param name="Nodes">How many elements the look went through, for the log: the look's cost is its size.</param>
/// <param name="Whole">False when the look was given up on, for size or for time: what it did not see is not known to be absent.</param>
/// <param name="SendSeen">A send button was there, on or off: the names fit the app, whatever the box holds.</param>
public readonly record struct ClaudeButtons(bool Stop, bool SendReady, bool CodeStop, bool CodeSendReady, int Nodes, bool Whole = true, bool SendSeen = false);

/// <summary>
/// The walk through Claude Desktop's accessibility tree, for the four buttons the Windows
/// watcher finds with one UI Automation query. The Accessibility API has no query: the tree
/// is walked, one element at a time.
///
/// Of every element only its role is asked. A label is asked of buttons alone, so the
/// conversation, which is in the same tree as static text, is never read: no AXValue
/// anywhere, and no label of anything that is not a button.
/// </summary>
public static class AxButtons
{
    /// <summary>A long conversation is thousands of elements; past this the look gives up rather than hold Claude up.</summary>
    public const int MaxNodes = 20000;
    public const int MaxDepth = 100;

    /// <summary>
    /// The application itself. With the screen locked, Claude Desktop answered a question
    /// about what is under it with itself, and that with itself again, each time beside its
    /// whole menu bar (measured on a Mac, 2026-10-05: 81 applications deep, 18 374 menu items,
    /// 20 558 elements, a second to walk). It is no window and holds no button, so it is
    /// neither counted as one nor gone into.
    /// </summary>
    public const string ApplicationRole = "AXApplication";

    /// <summary>Whether what an app gave as a window is one, and not the app again.</summary>
    public static bool IsWindow(IAxNode node) => node.Role != ApplicationRole;

    /// <summary>
    /// How long one look may take. Every question waits on Claude Desktop, up to a second each
    /// when it does not answer, so a count alone does not bound a look: on a runner where the
    /// app was starting up, one went on for nine minutes (2026-10-01).
    /// </summary>
    public static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(2);

    /// <param name="tuning">The names and roles to look for; the code's own when null (<see cref="WindowTuning"/>).</param>
    public static ClaudeButtons Look(IEnumerable<IAxNode> windows, TimeProvider? clock = null, WindowTuning? tuning = null)
    {
        clock ??= TimeProvider.System;
        var seen = new Seen { Clock = clock, Began = clock.GetTimestamp(), By = tuning ?? WindowTuning.Claude };
        foreach (var window in windows) Walk(window, 0, seen);
        return new ClaudeButtons(seen.Stop, seen.SendReady, seen.CodeStop, seen.CodeSendReady, seen.Nodes, !seen.Partial, seen.SendSeen);
    }

    private static void Walk(IAxNode node, int depth, Seen seen)
    {
        if (seen.GaveUp) return;
        if (seen.Nodes >= MaxNodes || seen.Clock.GetElapsedTime(seen.Began) > MaxTime)
        {
            seen.GaveUp = seen.Partial = true;
            return;
        }
        if (depth > MaxDepth)
        {
            // This branch only: the rest of the tree is still worth the look.
            seen.Partial = true;
            return;
        }
        var role = node.Role;
        if (role == ApplicationRole) return;
        seen.Nodes++;

        var by = seen.By;
        if (role is not null && by.ButtonRoles.Contains(role) && node.Label is { } label)
        {
            // The same reading as the Windows watcher's: a stop button counts whether it is on
            // or not, a send button only while it is on, which is while there is text in the box.
            if (by.StopLabels.Contains(label)) seen.Stop = true;
            else if (by.SendLabels.Contains(label))
            {
                seen.SendSeen = true;
                seen.SendReady |= node.Enabled;
            }
            else if (by.CodeStopLabels.Contains(label)) seen.CodeStop = true;
            else if (by.CodeSendLabels.Contains(label)) seen.CodeSendReady |= node.Enabled;
        }

        node.Children(child => Walk(child, depth + 1, seen));
    }

    private sealed class Seen
    {
        public bool Stop, SendReady, SendSeen, CodeStop, CodeSendReady;
        public int Nodes;
        public bool GaveUp, Partial;
        public required TimeProvider Clock;
        public required WindowTuning By;
        public long Began;
    }
}
