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

    // The screen locked, 2026-10-05: the app under itself, with its menu bar, eighty deep.
    [Fact]
    public void The_app_given_as_its_own_window_is_no_window_and_is_not_gone_into()
    {
        var app = new Node("AXApplication", children: [new Node("AXApplication", children: [Group(Button("Stop response"))]), new Node("AXMenuBar")]);
        Assert.False(AxButtons.IsWindow(app));
        Assert.True(AxButtons.IsWindow(new Node("AXWindow")));

        var seen = AxButtons.Look([app]);
        Assert.Equal(0, seen.Nodes);
        Assert.False(seen.Stop);

        // Under a real window it is passed over, and the rest of the window is still read.
        var window = new Node("AXWindow", children: [app, Group(Button("Stop response"))]);
        Assert.True(AxButtons.Look([window]).Stop);
        Assert.Equal(3, AxButtons.Look([window]).Nodes);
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

    // ------------------------------------------------------------ the tuning

    private static WindowTuning Tuned(params (string Name, object Value)[] values)
    {
        var store = new MemorySettingsStore();
        foreach (var (name, value) in values) store.Set(WindowTuning.ClaudePrefix + name, value);
        return WindowTuning.ReadClaude(store);
    }

    [Fact]
    public void With_nothing_in_the_file_the_tuning_is_the_codes_own()
    {
        var tuning = Tuned();
        Assert.Empty(tuning.FromFile);
        Assert.Equal([ClaudeDesktopLabels.Stop], tuning.StopLabels);
        Assert.Equal([ClaudeDesktopLabels.Send], tuning.SendLabels);
        Assert.Equal(WindowTuning.Claude.Look, tuning.Look);
        Assert.Equal(WindowTuning.ClaudeCpu, tuning.Cpu);
        Assert.Equal(CoveredAs.Shown, tuning.Covered);
        Assert.Equal(MinimisedAs.Still, tuning.Minimised);
        Assert.Contains("the code's own", tuning.Describe());
    }

    [Fact]
    public void A_name_from_the_file_is_the_one_looked_for()
    {
        var tuning = Tuned(("StopLabels", new[] { "Stop generating", "Stop response" }), ("ButtonRoles", new[] { "AXLink" }));
        Assert.Equal(["StopLabels", "ButtonRoles"], tuning.FromFile);
        Assert.Contains("StopLabels", tuning.Describe());

        Assert.True(AxButtons.Look([Group(new Node("AXLink", "Stop generating"))], tuning: tuning).Stop);
        // The file's roles replace the code's: a button is no longer one.
        Assert.False(AxButtons.Look([Group(Button("Stop response"))], tuning: tuning).Stop);
        // What the file does not name stays the code's.
        Assert.True(AxButtons.Look([Group(new Node("AXLink", "Send message"))], tuning: tuning).SendReady);
    }

    [Fact]
    public void A_value_that_cannot_be_read_is_the_default_and_is_not_said_to_be_from_the_file()
    {
        var tuning = Tuned(
            ("StopLabels", Array.Empty<string>()),
            ("SendLabels", "Send message"),          // a string where a list belongs
            ("LookMs", 5),                            // faster than any look should be
            ("TypingLookMs", 60000),
            ("Cpu", "fast"),
            ("Covered", "sometimes"));
        Assert.Empty(tuning.FromFile);
        Assert.Equal([ClaudeDesktopLabels.Stop], tuning.StopLabels);
        Assert.Equal(WindowTuning.Claude.Look, tuning.Look);
        Assert.Equal(WindowTuning.Claude.TypingLook, tuning.TypingLook);
        Assert.Equal(CoveredAs.Shown, tuning.Covered);
    }

    [Fact]
    public void The_looks_and_the_cpu_and_covered_are_read()
    {
        var tuning = Tuned(("LookMs", 250), ("TypingLookMs", 100), ("Cpu", "1.5, 20, 0.8, 4, 2"), ("Covered", "still"));
        Assert.Equal(TimeSpan.FromMilliseconds(250), tuning.Look);
        Assert.Equal(TimeSpan.FromMilliseconds(100), tuning.TypingLook);
        Assert.Equal(new MinimisedAnswer.Shape(1.5, 20, 0.8, 4, 2), tuning.Cpu);
        Assert.Equal(CoveredAs.Still, tuning.Covered);
    }

    [Theory]
    [InlineData("0.2,3,0.15,5,3", true)]
    [InlineData("0.2,3,0.15,5", false)]        // four
    [InlineData("3,0.2,0.15,5,3", false)]      // the band upside down
    [InlineData("0.2,3,0.5,5,3", false)]       // quiet above where streaming starts
    [InlineData("0.2,3,0.15,0,3", false)]      // no seconds of streaming
    [InlineData("0,2;3,0.15,5,3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_cpu_shape_is_five_numbers_that_make_a_band(string? text, bool reads)
    {
        Assert.Equal(reads, WindowTuning.ParseShape(text) is not null);
    }

    // The file the Mac app really reads: a JSON object beside the log.
    [Fact]
    public void The_tuning_comes_out_of_settings_json()
    {
        var path = Path.Combine(Path.GetTempPath(), "viblyy-tuning-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            File.WriteAllText(path, """
                {
                  "DuckLevel": 15,
                  "ClaudeDesktop.StopLabels": ["Stop"],
                  "ClaudeDesktop.LookMs": 300,
                  "ClaudeDesktop.Cpu": "1,10,0.5,5,3"
                }
                """);
            var tuning = WindowTuning.ReadClaude(new JsonSettingsStore(path));
            Assert.Equal(["Stop"], tuning.StopLabels);
            Assert.Equal(TimeSpan.FromMilliseconds(300), tuning.Look);
            Assert.Equal(new MinimisedAnswer.Shape(1, 10, 0.5, 5, 3), tuning.Cpu);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ------------------------------------------------------------ the ChatGPT app

    [Fact]
    public void The_chatgpt_apps_buttons_are_its_own_names_and_it_has_no_code_tab()
    {
        var by = WindowTuning.ReadChatGpt(new MemorySettingsStore());
        Assert.Empty(by.FromFile);
        Assert.Equal(ChatGptShapes.StopLabels, by.StopLabels);
        Assert.Empty(by.CodeStopLabels);

        var streaming = AxButtons.Look([Group(Button("Stop"), Button("Send", enabled: false))], tuning: by);
        Assert.True(streaming.Stop);
        Assert.False(streaming.SendReady);
        Assert.True(streaming.SendSeen);
        // Read by Claude's names the same tree is the Code tab's: the two apps do not share a reading.
        Assert.False(AxButtons.Look([Group(Button("Stop"))]).Stop);
        Assert.True(AxButtons.Look([Group(Button("Stoppa"))], tuning: by).Stop);
        // Claude's own names are nothing to it.
        Assert.False(AxButtons.Look([Group(Button("Stop response"))], tuning: by).Stop);
    }

    [Fact]
    public void The_chatgpt_app_is_tuned_under_its_own_prefix()
    {
        var store = new MemorySettingsStore();
        store.Set(WindowTuning.ChatGptPrefix + "StopLabels", new[] { "Stop generating" });
        store.Set(WindowTuning.ChatGptPrefix + "Minimised", "read");
        store.Set(WindowTuning.ClaudePrefix + "LookMs", 300);

        var chatGpt = WindowTuning.ReadChatGpt(store);
        Assert.Equal(["Stop generating"], chatGpt.StopLabels);
        Assert.Equal(MinimisedAs.Read, chatGpt.Minimised);
        Assert.Equal(WindowTuning.ChatGpt.Look, chatGpt.Look);

        var claude = WindowTuning.ReadClaude(store);
        Assert.Equal([ClaudeDesktopLabels.Stop], claude.StopLabels);
        Assert.Equal(MinimisedAs.Still, claude.Minimised);
        Assert.Equal(TimeSpan.FromMilliseconds(300), claude.Look);
    }

    [Fact]
    public void A_minimised_chatgpt_answer_ends_on_its_renderers_cpu_as_measured_on_a_mac()
    {
        // The renderers' CPU in ms each second from the minimise, as ps read it on a Mac with
        // eight cores, 2026-10-19 18:57:54: the answer streamed until about 18:58:07.
        int[] ms = [120, 60, 310, 60, 40, 30, 40, 30, 30, 50, 30, 60, 110, 0, 0, 0, 10, 0, 0];
        var answer = new MinimisedAnswer(ChatGptShapes.MacRendererCpuFor(8));
        var at = new DateTimeOffset(2026, 10, 19, 18, 57, 54, TimeSpan.FromHours(2));

        var ended = Enumerable.Range(0, ms.Length).First(i => answer.Sample(ms[i] / 80.0, at.AddSeconds(i)));

        // Three quiet seconds after the last one of the stream, and not before.
        Assert.Equal(15, ended);
    }

    [Fact]
    public void A_chatgpt_answer_written_in_front_ends_when_the_window_is_covered_after_it()
    {
        var shape = ChatGptShapes.MacRendererCpuFor(8);
        var turns = new StopButtonTurns(shape, covered: shape);
        var at = new DateTimeOffset(2026, 10, 19, 23, 39, 51, TimeSpan.FromHours(2));
        Assert.Equal("turn-start", turns.Observe(true, false, at));
        // Streaming in front, the renderers at 500 ms a second.
        for (var i = 1; i <= 5; i++) Assert.Null(turns.Observe(true, false, at.AddSeconds(i), cpu: 500 / 80.0));

        // Covered once it was done: the tree stands still with the button in it, the renderers quiet.
        var ended = Enumerable.Range(6, 20).First(i => turns.Observe(true, false, at.AddSeconds(i), cpu: 0, covered: true) is not null);

        // Three seconds to settle, then three quiet ones.
        Assert.Equal(11, ended);
    }

    [Fact]
    public void A_chatgpt_answer_still_thought_about_when_the_window_is_covered_does_not_end_on_the_quiet()
    {
        var shape = ChatGptShapes.MacRendererCpuFor(8);
        var turns = new StopButtonTurns(shape, covered: shape);
        var at = new DateTimeOffset(2026, 10, 19, 23, 39, 51, TimeSpan.FromHours(2));
        Assert.Equal("turn-start", turns.Observe(true, false, at));
        Assert.Null(turns.Observe(true, false, at.AddSeconds(1), cpu: 0));

        for (var i = 2; i < 40; i++) Assert.Null(turns.Observe(true, false, at.AddSeconds(i), cpu: 0, covered: true));
    }

    [Fact]
    public void A_button_known_is_a_stop_or_a_send_on_or_off()
    {
        var by = WindowTuning.ChatGpt;
        Assert.True(ChatGptWatcher.Known(AxButtons.Look([Group(Button("Send", enabled: false))], tuning: by)));
        Assert.True(ChatGptWatcher.Known(AxButtons.Look([Group(Button("Stop"))], tuning: by)));
        Assert.False(ChatGptWatcher.Known(AxButtons.Look([Group(Button("Senden"), Text("Stop"))], tuning: by)));
    }

    [Fact]
    public void Settings_says_when_the_chatgpt_apps_buttons_are_not_found()
    {
        Assert.StartsWith(WindowText.ChatGptLanguageTitle, MacText.ChatGptHint(allowed: true, unrecognised: true, following: true));
        Assert.Contains("Accessibility", MacText.ChatGptHint(allowed: false, unrecognised: false, following: true));
        Assert.Contains("Codex", MacText.ChatGptHint(allowed: true, unrecognised: false, following: true));
    }

    [Fact]
    public void While_the_chatgpt_apps_chat_is_not_followed_settings_says_so_and_never_blames_the_language()
    {
        var hint = MacText.ChatGptHint(allowed: true, unrecognised: true, following: false);
        Assert.Contains("not followed on a Mac yet", hint);
        Assert.Contains("Codex", hint);
        Assert.DoesNotContain(WindowText.ChatGptLanguageTitle, hint);
    }

    [Theory]
    [InlineData("/Applications/ChatGPT.app/Contents/MacOS/ChatGPT", "/Applications/ChatGPT.app")]
    [InlineData("/Applications/ChatGPT.app/Contents/MacOS/ChatGPTHelper", null)]
    [InlineData("/Applications/Claude.app/Contents/MacOS/Claude", null)]
    public void The_chatgpt_app_is_told_by_where_it_runs_from(string executable, string? bundle)
    {
        Assert.Equal(bundle, MacApp.BundleOf(executable, ChatGptWatcher.ProcessName));
    }

    // ------------------------------------------------------------ behind another app

    [Fact]
    public void Behind_is_another_app_in_front_and_never_a_guess()
    {
        Assert.False(ClaudeDesktopWatcher.IsBehind(claude: 100, frontmost: 100));
        Assert.True(ClaudeDesktopWatcher.IsBehind(claude: 100, frontmost: 200));
        Assert.False(ClaudeDesktopWatcher.IsBehind(claude: 100, frontmost: null));
    }

    [Fact]
    public void Settings_says_the_chat_is_never_read_allowed_or_not()
    {
        Assert.Contains("never read", MacText.DesktopHint(allowed: true));
        Assert.Contains("never read", MacText.DesktopHint(allowed: false));
        Assert.Contains("Accessibility", MacText.DesktopHint(allowed: false));
    }

    // ------------------------------------------------------------ the language

    [Fact]
    public void In_another_language_settings_says_so_before_anything_else()
    {
        var german = MacText.DesktopHint(allowed: true, locale: "de-DE");
        Assert.StartsWith(WindowText.LanguageTitle, german);
        Assert.Contains("German", german);
        Assert.Equal(MacText.DesktopHint(allowed: true), MacText.DesktopHint(allowed: true, locale: "en-US"));
        Assert.Equal(MacText.DesktopHint(allowed: false), MacText.DesktopHint(allowed: false, locale: null));
    }

    [Fact]
    public void The_macs_language_list_is_read_in_its_order()
    {
        // What `defaults read -g AppleLanguages` prints.
        const string printed = "(\n    \"sv-SE\",\n    \"en-SE\",\n    de\n)\n";
        Assert.Equal(["sv-SE", "en-SE", "de"], MacPlatform.LanguagesIn(printed));
        Assert.Empty(MacPlatform.LanguagesIn(""));
        Assert.Empty(MacPlatform.LanguagesIn("The domain/default pair of (kCFPreferencesAnyApplication, AppleLanguages) does not exist\n"));
    }

    [Fact]
    public void A_claude_never_set_takes_the_systems_first_language_it_has()
    {
        var before = AppPlatform.SystemLanguages;
        try
        {
            AppPlatform.SystemLanguages = () => ["sv-SE", "de-AT", "en-US"];
            Assert.Equal(["sv-SE", "de-AT", "en-US"], ClaudeLanguage.PreferredLanguages());
            Assert.Equal("de-DE", ClaudeLanguage.Effective(null, ClaudeLanguage.PreferredLanguages()));
            AppPlatform.SystemLanguages = () => [];
            Assert.Single(ClaudeLanguage.PreferredLanguages());
        }
        finally
        {
            AppPlatform.SystemLanguages = before;
        }
    }

    [Fact]
    public void Off_the_mac_nothing_is_allowed_and_nothing_is_called()
    {
        if (OperatingSystem.IsMacOS()) return;
        Assert.False(Accessibility.Allowed);
        Assert.False(Accessibility.Ask());
        Assert.Contains("macOS only", ClaudeDesktopWatcher.Describe());
        Assert.Contains("macOS only", ChatGptWatcher.Describe());
    }

    [Fact]
    public void The_Macs_level_hint_does_not_promise_a_sound_while_dragging()
    {
        Assert.Equal("20 % of the music's volume", MacText.LevelHint(20));
        Assert.Equal(WindowText.DuckLevelHint(Prefs.MinDuckLevel), MacText.LevelHint(Prefs.MinDuckLevel));
    }

    [Fact]
    public void The_Macs_theme_hint_names_no_flyout()
    {
        Assert.Equal("Dark, the default", MacText.ThemeHint(AppTheme.Dark));
        Assert.Equal("Light pages and cards", MacText.ThemeHint(AppTheme.Light));
    }
}
