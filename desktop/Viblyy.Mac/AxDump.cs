namespace Viblyy.Mac;

/// <summary>
/// <c>viblyy look buttons [app]</c>: every button in an app's windows, with each name the
/// Accessibility API gives it, for finding an app's stop and send buttons when the watcher's
/// names do not fit — the ChatGPT app for Mac, 2026-10-05, where neither the Windows app's
/// "Stop" nor "Send" was found and AppleScript took minutes over the same tree.
///
/// As in the watcher's own walk, only buttons are asked anything but their role: the
/// conversation is never read. The roles are counted, so a stop button that is not a button
/// to macOS shows as a role there is one of.
/// </summary>
public static class AxDump
{
    private static readonly string[] ButtonRoles = ["AXButton", "AXMenuButton", "AXPopUpButton", "AXCheckBox", "AXRadioButton"];

    public static string Buttons(string processName)
    {
        if (!OperatingSystem.IsMacOS()) return "read on macOS only";
        if (!Accessibility.Allowed) return "not allowed: give this terminal Accessibility (System Settings → Privacy & Security → Accessibility)";
        var (process, bundle) = MacApp.Find(processName);
        if (process is null) return $"{processName}: not running";
        using (process)
        {
            var app = Native.AXUIElementCreateApplication(process.Id);
            try
            {
                Native.AXUIElementSetMessagingTimeout(app, 1f);
                // Chromium builds its tree only when asked, and not at once (AxApp.Wake). The
                // ChatGPT app for Mac is Chromium since it took Codex in, and showed its frame
                // alone, twelve elements, until it was asked VoiceOver's way; it answered both
                // ways with an error, and built the tree all the same (2026-10-19). So the wait
                // is not left to the answers.
                var woke = Native.AXUIElementSetAttributeValue(app, Native.Names.ManualAccessibility, Native.True);
                var voiceOver = Native.AXUIElementSetAttributeValue(app, Native.Names.EnhancedUserInterface, Native.True);
                Thread.Sleep(TimeSpan.FromSeconds(1));
                var error = Native.AXUIElementCopyAttributeValue(app, Native.Names.Windows, out var windows);
                if (error != 0 || windows == 0) return $"{processName} ({bundle}): no windows (AX error {error})";
                var lines = new List<string>();
                var roles = new Dictionary<string, int>();
                var nodes = 0;
                var began = DateTime.UtcNow;
                try
                {
                    var count = Native.CFArrayGetCount(windows);
                    for (nint i = 0; i < count; i++) Walk(Native.CFArrayGetValueAtIndex(windows, i), 0);
                }
                finally
                {
                    Native.CFRelease(windows);
                }
                var took = (DateTime.UtcNow - began).TotalMilliseconds;
                var head = $"{processName} ({bundle}), AXManualAccessibility {(woke == 0 ? "accepted" : $"error {woke}")}, AXEnhancedUserInterface {(voiceOver == 0 ? "accepted" : $"error {voiceOver}")}: {nodes} elements in {took:F0} ms";
                var counted = string.Join(", ", roles.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {r.Value}"));
                return $"{head}\nroles: {counted}\nbuttons (role | description | title | identifier | help | enabled):\n{string.Join("\n", lines)}";

                void Walk(nint element, int depth)
                {
                    if (nodes >= AxButtons.MaxNodes || depth > AxButtons.MaxDepth || DateTime.UtcNow - began > TimeSpan.FromSeconds(10)) return;
                    var role = Native.StringAttribute(element, Native.Names.Role) ?? "?";
                    if (role == AxButtons.ApplicationRole) return;
                    nodes++;
                    roles[role] = roles.GetValueOrDefault(role) + 1;
                    if (ButtonRoles.Contains(role))
                    {
                        string Say(nint name) => Native.StringAttribute(element, name) ?? "";
                        var subrole = Say(Native.Names.Subrole);
                        lines.Add($"{role}{(subrole.Length > 0 ? "/" + subrole : "")} | {Say(Native.Names.Description)} | {Say(Native.Names.Title)} | {Say(Native.Names.Identifier)} | {Say(Native.Names.Help)} | {(Native.BoolAttribute(element, Native.Names.Enabled) != false ? "on" : "off")}");
                    }
                    if (Native.AXUIElementCopyAttributeValue(element, Native.Names.Children, out var children) != 0 || children == 0) return;
                    try
                    {
                        if (Native.CFGetTypeID(children) != Native.CFArrayGetTypeID()) return;
                        var n = Native.CFArrayGetCount(children);
                        for (nint i = 0; i < n; i++) Walk(Native.CFArrayGetValueAtIndex(children, i), depth + 1);
                    }
                    finally
                    {
                        Native.CFRelease(children);
                    }
                }
            }
            finally
            {
                Native.CFRelease(app);
            }
        }
    }
}
