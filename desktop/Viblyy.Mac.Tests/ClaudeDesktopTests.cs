namespace Viblyy.Mac.Tests;

/// <summary>
/// The walk through Claude Desktop's accessibility tree, against a tree made here: which
/// buttons it finds, and that it never asks anything but a button what it is called. The real
/// tree is on a Mac with Claude Desktop in it (docs/macos.md).
/// </summary>
public sealed class ClaudeDesktopTests
{
    private sealed class SlowNode(Microsoft.Extensions.Time.Testing.FakeTimeProvider clock, TimeSpan each) : Node("AXStaticText")
    {
        public override string? Role
        {
            get
            {
                clock.Advance(each);
                return base.Role;
            }
        }
    }

    private class Node(string role, string? label = null, bool enabled = true, params Node[] children) : IAxNode
    {
        public int LabelAsked;

        public virtual string? Role => role;

        public string? Label
        {
            get
            {
                LabelAsked++;
                return label;
            }
        }

        public bool Enabled => enabled;

        public void Children(Action<IAxNode> each)
        {
            foreach (var child in children) each(child);
        }
    }

    private static Node Group(params Node[] children) => new("AXGroup", children: children);
    private static Node Button(string label, bool enabled = true) => new("AXButton", label, enabled);
    private static Node Text(string said) => new("AXStaticText", said);

    [Fact]
    public void The_chats_stop_button_is_found_under_the_page()
    {
        var window = new Node("AXWindow", "Claude", children: Group(Group(Text("…"), Group(Button("Stop response")))));
        var seen = AxButtons.Look([window]);
        Assert.True(seen.Stop);
        Assert.False(seen.SendReady);
        Assert.False(seen.CodeStop);
        Assert.Equal(6, seen.Nodes);
    }

    [Fact]
    public void A_send_button_counts_only_while_it_is_on()
    {
        Assert.False(AxButtons.Look([Group(Button("Send message", enabled: false))]).SendReady);
        Assert.True(AxButtons.Look([Group(Button("Send message"))]).SendReady);
        // Two in the tree, one off: text in the box is the one that is on.
        Assert.True(AxButtons.Look([Group(Button("Send message", enabled: false), Button("Send message"))]).SendReady);
    }

    [Fact]
    public void The_code_tabs_buttons_are_their_own()
    {
        var seen = AxButtons.Look([Group(Button("Stop"), Button("Send", enabled: false))]);
        Assert.True(seen.CodeStop);
        Assert.False(seen.CodeSendReady);
        Assert.False(seen.Stop);
        Assert.False(seen.SendReady);
    }

    [Fact]
    public void A_stop_button_counts_whether_it_is_on_or_not()
    {
        Assert.True(AxButtons.Look([Group(Button("Stop response", enabled: false))]).Stop);
    }

    [Fact]
    public void A_button_called_something_else_is_nothing()
    {
        var seen = AxButtons.Look([Group(Button("Stop responses"), Button("Send"), new Node("AXMenuButton", "Send message"))]);
        Assert.False(seen.Stop);
        Assert.True(seen.CodeSendReady);
        Assert.True(seen.SendReady);   // a menu button is a button too
    }

    [Fact]
    public void Only_a_button_is_asked_what_it_is_called()
    {
        var text = Text("what someone wrote to Claude");
        var box = new Node("AXTextArea", "a draft");
        var window = new Node("AXWindow", "Claude", children: [text, box, Button("Stop response")]);
        Assert.True(AxButtons.Look([window]).Stop);
        Assert.Equal(0, text.LabelAsked);
        Assert.Equal(0, box.LabelAsked);
        Assert.Equal(0, window.LabelAsked);
    }

    [Fact]
    public void Every_window_shown_is_looked_through()
    {
        var seen = AxButtons.Look([Group(Text("…")), Group(Button("Stop response"))]);
        Assert.True(seen.Stop);
    }

    [Fact]
    public void A_tree_too_large_is_given_up_on_not_walked_to_the_end()
    {
        var many = Enumerable.Range(0, AxButtons.MaxNodes + 500).Select(_ => Text("…")).ToArray();
        var seen = AxButtons.Look([Group(many), Group(Button("Stop response"))]);
        Assert.Equal(AxButtons.MaxNodes, seen.Nodes);
        Assert.False(seen.Stop);
        Assert.False(seen.Whole);
    }

    // Every question waits on Claude Desktop. One that is not answering must cost a look its
    // two seconds, not its twenty thousand elements.
    [Fact]
    public void A_tree_too_slow_is_given_up_on_by_the_clock()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var slow = Enumerable.Range(0, 10).Select(_ => (Node)new SlowNode(clock, TimeSpan.FromSeconds(1))).ToArray();
        var seen = AxButtons.Look([Group(slow), Group(Button("Stop response"))], clock);
        Assert.False(seen.Whole);
        Assert.False(seen.Stop);
        Assert.True(seen.Nodes < 6);
    }

    [Fact]
    public void A_whole_look_says_so()
    {
        Assert.True(AxButtons.Look([Group(Button("Stop response"))]).Whole);
    }

    [Fact]
    public void A_tree_too_deep_is_given_up_on()
    {
        var node = Button("Stop response");
        for (var i = 0; i <= AxButtons.MaxDepth; i++) node = Group(node);
        // The branch is left, the rest is still looked through, and the look is not whole.
        var seen = AxButtons.Look([node, Group(Button("Send message"))]);
        Assert.False(seen.Stop);
        Assert.True(seen.SendReady);
        Assert.False(seen.Whole);
    }

    [Theory]
    [InlineData("/Applications/Claude.app/Contents/MacOS/Claude", "/Applications/Claude.app")]
    [InlineData("/Users/someone/Applications/Claude.app/Contents/MacOS/Claude", "/Users/someone/Applications/Claude.app")]
    [InlineData("/Applications/Claude.app/Contents/Frameworks/Claude Helper.app/Contents/MacOS/Claude Helper", null)]
    [InlineData("/Users/someone/.local/bin/claude", null)]
    [InlineData("/opt/tools/Contents/MacOS/Claude", null)]
    [InlineData(null, null)]
    public void The_app_is_told_by_where_it_runs_from(string? executable, string? bundle)
    {
        Assert.Equal(bundle, ClaudeDesktopWatcher.BundleOf(executable));
    }

    [Fact]
    public void Only_what_runs_inside_the_bundle_counts_toward_its_cpu()
    {
        const string bundle = "/Applications/Claude.app";
        Assert.True(ClaudeDesktopWatcher.IsInside(bundle, "/Applications/Claude.app/Contents/MacOS/Claude"));
        Assert.True(ClaudeDesktopWatcher.IsInside(bundle, "/Applications/Claude.app/Contents/Frameworks/Claude Helper (Renderer).app/Contents/MacOS/Claude Helper (Renderer)"));
        Assert.False(ClaudeDesktopWatcher.IsInside(bundle, "/Applications/Claude.app2/Contents/MacOS/Claude"));
        Assert.False(ClaudeDesktopWatcher.IsInside(bundle, "/Users/someone/.local/bin/claude"));
        Assert.False(ClaudeDesktopWatcher.IsInside(bundle, null));
    }

    [Fact]
    public void Settings_says_the_chat_is_never_read_allowed_or_not()
    {
        Assert.Contains("never read", SettingsWindow.DesktopHint(allowed: true));
        Assert.Contains("never read", SettingsWindow.DesktopHint(allowed: false));
        Assert.Contains("Accessibility", SettingsWindow.DesktopHint(allowed: false));
    }

    [Fact]
    public void Off_the_mac_nothing_is_allowed_and_nothing_is_called()
    {
        if (OperatingSystem.IsMacOS()) return;
        Assert.False(Accessibility.Allowed);
        Assert.False(Accessibility.Ask());
        Assert.Contains("macOS only", ClaudeDesktopWatcher.Describe());
    }
}
