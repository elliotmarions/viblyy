using System.Diagnostics;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Viblyy;

/// <summary>
/// Source 2 of the desktop plan, for Claude Desktop's chat: reads the chat's stop button
/// through UI Automation and hands what it sees to <see cref="StopButtonTurns"/>. Step D6a.
///
/// It looks rather than listens. Chromium's UIA events are not measured, while one
/// <c>FindFirst</c> for a named button is, and a look every half second is well inside the
/// 1.2 s grace that follows every end anyway.
///
/// Nothing is read but the button's presence. The chat's text is in the same tree, and it is
/// never asked for.
///
/// Its own thread: UIA calls into another process, and a UI thread that waits on it would
/// freeze the tray's menu. The thread is MTA, as UIA clients should be.
/// </summary>
public sealed class ClaudeDesktopWatcher(Action<Signal> post, Action<string> log)
{
    public const string Source = "claude-desktop";

    /// <summary>
    /// One conversation, not one per chat. The chat has no id to read from outside, and there
    /// is one window to look at, so everything it says is one session to the tracker.
    /// </summary>
    public const string Session = "chat";

    /// <summary>
    /// The chat's stop button, as measured. The Code tab's button is called "Stop" and is left
    /// out on purpose: the Code tab is followed through its hooks, and two sources for one
    /// turn say the same thing at different times. A Swedish label has not been measured; a
    /// label that is guessed is one that dies quietly.
    /// </summary>
    public static readonly string[] StopLabels = ["Stop response"];

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LookForWindow = TimeSpan.FromSeconds(5);

    private const int ButtonControlType = 50000; // UIA_ButtonControlTypeId
    private const int ClassNameProperty = 30012; // UIA_ClassNamePropertyId
    private const int ControlTypeProperty = 30003; // UIA_ControlTypePropertyId
    private const int NameProperty = 30005; // UIA_NamePropertyId

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        var uia = new CUIAutomation8();
        var windowCondition = uia.CreatePropertyCondition(ClassNameProperty, "Chrome_WidgetWin_1");
        var stopCondition = uia.CreateAndCondition(
            uia.CreatePropertyCondition(ControlTypeProperty, ButtonControlType),
            StopLabels.Length == 1
                ? uia.CreatePropertyCondition(NameProperty, StopLabels[0])
                : uia.CreateOrConditionFromArray(StopLabels.Select(l => uia.CreatePropertyCondition(NameProperty, l)).ToArray()));

        var turns = new StopButtonTurns();
        IUIAutomationElement? window = null;
        nint handle = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (window is null || !IsWindow(handle))
                {
                    if (window is not null)
                    {
                        log("Claude Desktop closed");
                        turns.Forget();
                    }
                    (window, handle) = FindWindow(uia, windowCondition);
                    if (window is null)
                    {
                        ct.WaitHandle.WaitOne(LookForWindow);
                        continue;
                    }
                    log("following Claude Desktop's chat");
                }

                var minimised = IsIconic(handle);
                // A minimised window's tree is standing still; asking it costs Claude CPU for
                // an answer that is known to be stale.
                var present = !minimised && window.FindFirst(TreeScope.TreeScope_Descendants, stopCondition) is not null;

                if (turns.Observe(present, minimised, DateTimeOffset.UtcNow) is { } ev)
                    post(new Signal(Source, ev, Session, null));
            }
            catch (COMException e)
            {
                // The window went away between two calls, or Chromium rebuilt its tree. Look
                // for the window again rather than trusting the element.
                log($"lost Claude Desktop's window ({e.HResult:X8}), looking again");
                window = null;
            }

            ct.WaitHandle.WaitOne(Look);
        }
    }

    // The top-level Chromium window that belongs to claude.exe. Claude Desktop is Electron,
    // so its class is Chromium's; the process is what tells it from a browser.
    private static (IUIAutomationElement? Window, nint Handle) FindWindow(CUIAutomation8 uia, IUIAutomationCondition condition)
    {
        var candidates = uia.GetRootElement().FindAll(TreeScope.TreeScope_Children, condition);
        for (var i = 0; i < candidates.Length; i++)
        {
            var element = candidates.GetElement(i);
            if (!IsClaude(element.CurrentProcessId)) continue;
            var handle = (nint)element.CurrentNativeWindowHandle;
            if (handle != 0 && IsWindowVisible(handle)) return (element, handle);
        }
        return (null, 0);
    }

    private static bool IsClaude(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return string.Equals(process.ProcessName, "claude", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
}
