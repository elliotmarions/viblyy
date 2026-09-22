using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Viblyy;

/// <summary>
/// Claude Desktop's Code tab, read through UI Automation for the one thing its hooks cannot
/// say: the moment Claude's answer appears. The rules are in <see cref="CodeTabAnswers"/>;
/// this is the looking.
///
/// It reads what each row of the message list is and how tall it is — the kind of control,
/// and the labels of the few that name the structure ("Message actions", "Message 17"). The
/// text of the conversation is never asked for.
///
/// It looks four times a second while the tab's Stop button stands and once a second
/// otherwise, and not at all while the window is minimised, where the tree stands still.
/// The hooks' <c>Stop</c> is then what puts the music down, as in a terminal.
/// </summary>
public sealed class CodeTabWatcher(Action<Signal> post, Action<string> log)
{
    /// <summary>The words it says are about a Claude Code session; which one is the tracker's to decide.</summary>
    public const string Source = "claude-code-tab";

    /// <summary>The Code tab's stop button, measured 2026-09-22. The chat's is "Stop response".</summary>
    public const string StopLabel = "Stop";

    /// <summary>The message list's label. The outer scroller carries it too; the list is the innermost.</summary>
    public const string ListLabel = "Chat messages";

    /// <summary>
    /// The start of the running turn. It holds the first text, or the first tool rows: in a
    /// turn that opened with a tool, every row of it was inside (measured 2026-09-22).
    /// </summary>
    public const string StreamingLabel = "Currently streaming message";

    private static readonly TimeSpan LookWhileRunning = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookForWindow = TimeSpan.FromSeconds(5);

    private const int ButtonControlType = 50000;   // UIA_ButtonControlTypeId
    private const int GroupControlType = 50026;    // UIA_GroupControlTypeId
    private const int ListControlType = 50008;     // UIA_ListControlTypeId
    private const int TableControlType = 50036;    // UIA_TableControlTypeId
    private const int ToolBarControlType = 50021;  // UIA_ToolBarControlTypeId
    private const int ClassNameProperty = 30012;
    private const int ControlTypeProperty = 30003;
    private const int NameProperty = 30005;

    /// <summary>The working row is one line with a button in it; anything taller is something else.</summary>
    private const double WorkingRowMaxHeight = 40;

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        var uia = new CUIAutomation8();
        var walker = uia.ControlViewWalker;
        var windowCondition = uia.CreatePropertyCondition(ClassNameProperty, "Chrome_WidgetWin_1");
        var stopCondition = uia.CreateAndCondition(
            uia.CreatePropertyCondition(ControlTypeProperty, ButtonControlType),
            uia.CreatePropertyCondition(NameProperty, StopLabel));
        var anyButton = uia.CreatePropertyCondition(ControlTypeProperty, ButtonControlType);
        var listCondition = uia.CreateAndCondition(
            uia.CreatePropertyCondition(ControlTypeProperty, GroupControlType),
            uia.CreatePropertyCondition(NameProperty, ListLabel));

        var answers = new CodeTabAnswers();
        IUIAutomationElement? window = null;
        nint handle = 0;
        var running = false;
        List<TailItem> seen = [];
        var slowest = TimeSpan.Zero;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (window is null || !IsWindow(handle))
                {
                    answers.Forget();
                    (window, handle) = ClaudeDesktopWatcher.FindWindow(uia, windowCondition);
                    if (window is null)
                    {
                        ct.WaitHandle.WaitOne(LookForWindow);
                        continue;
                    }
                }

                if (IsIconic(handle))
                {
                    running = false;
                    answers.Forget();
                }
                else
                {
                    var wasRunning = running;
                    var started = DateTimeOffset.Now;
                    running = window.FindFirst(TreeScope.TreeScope_Descendants, stopCondition) is not null;
                    if (running != wasRunning) log(running ? "a turn is running in the Code tab" : "the Code tab's turn is over");
                    if (wasRunning && !running && !answers.Announced) log($"no answer seen this turn; looks took up to {slowest.TotalMilliseconds:0} ms, the last one ended {Shape(seen)}");
                    if (!wasRunning && running) slowest = TimeSpan.Zero;

                    var children = running ? Read(window, walker, listCondition, anyButton, Scale(handle)) : [];
                    if (running)
                    {
                        seen = children;
                        var took = DateTimeOffset.Now - started;
                        if (took > slowest) slowest = took;
                    }
                    if (answers.Observe(running, children) is { } ev)
                    {
                        log(ev == "answer" ? "the answer appeared in the Code tab" : "a tool ran after what looked like the answer");
                        post(new Signal(Source, ev));
                    }
                }
            }
            catch (COMException e)
            {
                log($"lost the Code tab ({e.HResult:X8}), looking again");
                window = null;
            }

            ct.WaitHandle.WaitOne(running ? LookWhileRunning : Look);
        }
    }

    /// <summary>The message list's children, each as the kind of thing it is and its height.</summary>
    private static List<TailItem> Read(IUIAutomationElement window, IUIAutomationTreeWalker walker, IUIAutomationCondition listCondition,
        IUIAutomationCondition anyButton, double scale)
    {
        var lists = window.FindAll(TreeScope.TreeScope_Descendants, listCondition);
        if (lists.Length == 0) return [];
        var list = lists.GetElement(lists.Length - 1);

        var children = new List<TailItem>();
        for (var child = walker.GetFirstChildElement(list); child is not null; child = walker.GetNextSiblingElement(child))
        {
            var rect = child.CurrentBoundingRectangle;
            var height = Math.Max(0, rect.bottom - rect.top) / scale;
            children.Add(child.CurrentControlType switch
            {
                ButtonControlType => new TailItem(TailKind.Tool, height),
                ToolBarControlType when child.CurrentName == "Message actions" => new TailItem(TailKind.Boundary, height),
                GroupControlType when child.CurrentName.StartsWith("Message ", StringComparison.Ordinal) => new TailItem(TailKind.Boundary, height),
                GroupControlType when child.CurrentName == StreamingLabel =>
                    child.FindFirst(TreeScope.TreeScope_Descendants, anyButton) is not null
                        ? new TailItem(TailKind.Tool, height)
                        : new TailItem(TailKind.Content, height),
                GroupControlType when child.CurrentName.Length == 0 && height <= WorkingRowMaxHeight => new TailItem(TailKind.Working, height),
                GroupControlType or ListControlType or TableControlType => new TailItem(TailKind.Content, height, Block: true),
                _ => new TailItem(TailKind.Content, height),
            });
        }

        // Only the last short group is the working row. One further up is a short code block.
        for (var i = 0; i < children.Count - 1; i++)
            if (children[i].Kind == TailKind.Working) children[i] = children[i] with { Kind = TailKind.Content, Block = true };
        return children;
    }

    /// <summary>The bottom of the list as kinds and heights, for the log. Never any text.</summary>
    private static string Shape(List<TailItem> children) =>
        children.Count == 0 ? "with nothing read"
            : string.Join(" ", children.TakeLast(8).Select(c => $"{c.Kind}{(c.Block ? "+" : "")}:{c.Height:0}"));

    private static double Scale(nint handle)
    {
        var dpi = GetDpiForWindow(handle);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);
}
