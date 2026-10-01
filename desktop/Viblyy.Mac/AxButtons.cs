namespace Viblyy.Mac;

/// <summary>What one look at Claude Desktop's windows found: the chat's two buttons and the Code tab's two.</summary>
/// <param name="Nodes">How many elements the look went through, for the log: the look's cost is its size.</param>
public readonly record struct ClaudeButtons(bool Stop, bool SendReady, bool CodeStop, bool CodeSendReady, int Nodes);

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
    /// <summary>The roles a web page's button can come out as.</summary>
    public static readonly string[] ButtonRoles = ["AXButton", "AXMenuButton", "AXPopUpButton"];

    /// <summary>A long conversation is thousands of elements; past this the look gives up rather than hold Claude up.</summary>
    public const int MaxNodes = 20000;
    public const int MaxDepth = 100;

    public static ClaudeButtons Look(IEnumerable<IAxNode> windows)
    {
        var seen = new Seen();
        foreach (var window in windows) Walk(window, 0, seen);
        return new ClaudeButtons(seen.Stop, seen.SendReady, seen.CodeStop, seen.CodeSendReady, seen.Nodes);
    }

    private static void Walk(IAxNode node, int depth, Seen seen)
    {
        if (seen.Nodes >= MaxNodes || depth > MaxDepth) return;
        seen.Nodes++;

        if (node.Role is { } role && ButtonRoles.Contains(role))
        {
            // The same reading as the Windows watcher's: a stop button counts whether it is on
            // or not, a send button only while it is on, which is while there is text in the box.
            switch (node.Label)
            {
                case ClaudeDesktopLabels.Stop: seen.Stop = true; break;
                case ClaudeDesktopLabels.Send: seen.SendReady |= node.Enabled; break;
                case ClaudeDesktopLabels.CodeStop: seen.CodeStop = true; break;
                case ClaudeDesktopLabels.CodeSend: seen.CodeSendReady |= node.Enabled; break;
            }
        }

        node.Children(child => Walk(child, depth + 1, seen));
    }

    private sealed class Seen
    {
        public bool Stop, SendReady, CodeStop, CodeSendReady;
        public int Nodes;
    }
}
