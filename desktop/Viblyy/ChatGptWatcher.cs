using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Viblyy;

/// <summary>
/// The ChatGPT app's Chat mode, read from its window as Claude Desktop's chat is
/// (<see cref="ClaudeDesktopWatcher"/>). The app's Work mode is Codex and is followed through
/// its session files (<see cref="CodexWatcher"/>); the Chat mode is plain ChatGPT and writes
/// none (live 2026-09-28), so its stop button is what is left.
///
/// Measured 2026-09-28 with tools/measure-chatgpt-app.ps1, the app in Swedish, three turns
/// in Chat mode (architecture.md, "The ChatGPT app for Windows"):
///
/// <list type="bullet">
/// <item>"Stoppa" shows at the send and "Skicka" goes, in both modes.</item>
/// <item>In front it goes at the end.</item>
/// <item>Behind another window it went at the end once, and once stood until the window came
/// forward: Chromium stops drawing a window that is fully covered, and its tree stands still
/// with it. Minimised, it stood as Claude's does.</item>
/// <item>Hidden either way, the app streamed at 2.2–9 % of the machine and idled at 0.6–2.3 %
/// afterwards, so the CPU ends a hidden answer (<see cref="Cpu"/>). n=2, on one machine.</item>
/// <item>No file the app writes marks the end.</item>
/// </list>
///
/// A turn in Work mode shows the same button, and the session file says the same sooner and
/// in every window state. The tracker drops the button's turn when the file's comes within a
/// few seconds of it (<see cref="TurnTracker.HookTwin"/>).
///
/// Nothing is read but the buttons' presence. The conversation is in the same tree, and it
/// is never asked for.
/// </summary>
public sealed class ChatGptWatcher(Action<Signal> post, Action<string> log)
{
    public const string Source = CodexRollout.ChatGptSource;

    /// <summary>One session for the window, as for Claude Desktop's chat: there is one window to read.</summary>
    public const string Session = Sources.ChatGptWindow;

    /// <summary>
    /// The stop button, in Swedish and in English, both measured on 2026-09-28. Another
    /// language is not followed.
    /// </summary>
    public static readonly string[] StopLabels = ["Stoppa", "Stop"];

    /// <summary>The send button: "Skicka" and "Send", both measured.</summary>
    public static readonly string[] SendLabels = ["Skicka", "Send"];

    /// <summary>
    /// The ChatGPT app's CPU behind another window, where this watcher still reads its tree
    /// every half second and the app pays a little for each read: a stream at 2.2–9 % (spikes
    /// to 19 %) and 0.6–2.3 % after it, in the probe run and again live. The floor of the band
    /// sits above the idle's top, and one sample under it is a gap, not an end.
    /// </summary>
    public static readonly MinimisedAnswer.Shape Cpu = CpuFor(Environment.ProcessorCount);

    /// <summary>
    /// <see cref="Cpu"/> on a machine with <paramref name="cores"/> logical processors. The
    /// numbers were measured on four, where 2.5 % of the machine is 100 ms of CPU a second.
    /// The rule is held in milliseconds, so the same work reads the same on eight cores, where
    /// it is half the share.
    /// </summary>
    public static MinimisedAnswer.Shape CpuFor(int cores) => InMilliseconds(cores, streamingFrom: 100, streamingTo: 1200, quietAt: 96, plateau: 5, quiet: 3);

    /// <summary>
    /// Minimised, where nothing reads the tree, the app all but stops: live 2026-09-28 it
    /// streamed at 0.4–9.7 % in a ragged 2–10 s and then sat at 0.00 %, with a lone tick of
    /// 0.39 % (one scheduler tick on four cores) now and then. So the band starts above one
    /// tick, two seconds make a stream, and three at one tick or less end it. The first rule,
    /// the covered one, wanted five seconds over 2.5 % and never ended a minimised answer.
    /// Two turns, one machine.
    /// </summary>
    public static readonly MinimisedAnswer.Shape MinimisedCpu = MinimisedCpuFor(Environment.ProcessorCount);

    /// <summary>
    /// <see cref="MinimisedCpu"/> on <paramref name="cores"/> logical processors. Quiet is one
    /// scheduler tick a second (15.6 ms), 0.39 % on the four cores it was measured on.
    /// </summary>
    public static MinimisedAnswer.Shape MinimisedCpuFor(int cores) => InMilliseconds(cores, streamingFrom: 20, streamingTo: 1200, quietAt: 16, plateau: 2, quiet: 3);

    /// <summary>A rule in CPU milliseconds a second, as the share of the machine the samples come in.</summary>
    private static MinimisedAnswer.Shape InMilliseconds(int cores, double streamingFrom, double streamingTo, double quietAt, int plateau, int quiet)
    {
        var onePercent = Math.Max(1, cores) * 10.0;   // 1 % of the machine for a second, in ms
        return new(streamingFrom / onePercent, streamingTo / onePercent, quietAt / onePercent, plateau, quiet);
    }

    /// <summary>
    /// How long the window may be shown without one known button before the labels are
    /// called unknown. The composer's send button is there on nearly every page, so a
    /// minute of none is not someone reading a settings page.
    /// </summary>
    public static readonly TimeSpan UnknownAfter = TimeSpan.FromMinutes(1);

    /// <summary>
    /// No button the watcher knows has been seen in <see cref="UnknownAfter"/> of the window
    /// being shown: the app is in a language other than English or Swedish. Its Chat mode is
    /// then not followed; its Work mode is, through the session files, in any language.
    /// </summary>
    public bool Unrecognised { get; private set; }

    /// <summary>The process name, from the package <c>OpenAI.Codex</c>.</summary>
    public const string ProcessName = "ChatGPT";

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LookWhileTyping = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LookForWindow = TimeSpan.FromSeconds(5);

    private const int ButtonControlType = 50000; // UIA_ButtonControlTypeId
    private const int ClassNameProperty = 30012; // UIA_ClassNamePropertyId
    private const int ControlTypeProperty = 30003; // UIA_ControlTypePropertyId
    private const int NameProperty = 30005; // UIA_NamePropertyId

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // Setting up UI Automation can fail too: on 2026-09-28 it threw E_FAIL here at a start,
    // before the first log line, and the watcher was gone until the fault surfaced at Quit.
    // The loop below catches what the look throws; this catches what comes before it.
    private void Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Follow(ct);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log($"could not start UI Automation ({e.GetType().Name}: {e.Message}), trying again");
                ct.WaitHandle.WaitOne(LookForWindow);
            }
        }
    }

    private void Follow(CancellationToken ct)
    {
        var uia = new CUIAutomation8();
        var windowCondition = uia.CreatePropertyCondition(ClassNameProperty, "Chrome_WidgetWin_1");
        var buttonCondition = uia.CreateAndCondition(
            uia.CreatePropertyCondition(ControlTypeProperty, ButtonControlType),
            uia.CreateOrConditionFromArray(StopLabels.Concat(SendLabels)
                .Select(l => uia.CreatePropertyCondition(NameProperty, l)).ToArray()));

        var turns = new StopButtonTurns(MinimisedCpu, covered: Cpu);
        var cpu = new AppCpu();
        IUIAutomationElement? window = null;
        nint handle = 0;
        bool? wasPresent = null, wasMinimised = null, wasCovered = null;
        log("looking for the ChatGPT app's window");
        var seen = new List<string>();
        var unknownFor = TimeSpan.Zero;
        DateTimeOffset? lastLook = null;
        string? lastSeen = null;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (window is null || !IsWindow(handle))
                {
                    if (window is not null)
                    {
                        log("the ChatGPT app closed");
                        turns.Forget();
                    }
                    (window, handle) = FindWindow(uia, windowCondition, seen);
                    if (window is null)
                    {
                        // Once, and again whenever what is open changes: which programs have a
                        // Chromium window, by process name only, so a window that is never found
                        // can be told apart from a watcher that is not looking.
                        // Sorted: the order of Windows' own list shifts with focus, and read as
                        // it came the same programs logged a fresh line every few seconds.
                        var open = string.Join(", ", seen.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));
                        if (open != lastSeen) log($"no ChatGPT window among the Chromium windows of: {(open.Length > 0 ? open : "nothing")}");
                        lastSeen = open;
                        ct.WaitHandle.WaitOne(LookForWindow);
                        continue;
                    }
                    log("following the ChatGPT app's window");
                }

                var minimised = IsIconic(handle);
                var covered = !minimised && GetForegroundWindow() != handle;
                var present = false;
                var sendReady = false;
                if (!minimised)
                {
                    var buttons = window.FindAll(TreeScope.TreeScope_Descendants, buttonCondition);
                    for (var i = 0; i < buttons.Length; i++)
                    {
                        var button = buttons.GetElement(i);
                        var name = button.CurrentName;
                        if (SendLabels.Contains(name)) sendReady |= button.CurrentIsEnabled != 0;
                        else present = true;
                    }

                    // A button of ours seen at all: the app speaks a language the labels know.
                    // None for a minute of the window being shown is another language, or
                    // labels an update renamed. Minimised time does not count; nothing is read.
                    var step = lastLook is { } before ? DateTimeOffset.UtcNow - before : TimeSpan.Zero;
                    if (buttons.Length > 0) unknownFor = TimeSpan.Zero;
                    else if (step < TimeSpan.FromSeconds(5)) unknownFor += step;
                    var unknown = unknownFor >= UnknownAfter;
                    if (unknown != Unrecognised)
                    {
                        Unrecognised = unknown;
                        log(unknown
                            ? $"no button the watcher knows in {UnknownAfter.TotalSeconds:F0} s of the window being shown: the app is in another language, or its labels changed"
                            : "the ChatGPT app's buttons are known again");
                    }
                    lastLook = DateTimeOffset.UtcNow;
                }
                else lastLook = null;

                if (minimised != wasMinimised) log(minimised ? "window minimised" : "window shown");
                if (!minimised && covered != wasCovered) log(covered ? "window behind another" : "window in front");
                if (!minimised && present != wasPresent) log(present ? "stop button showed" : "stop button gone");
                wasMinimised = minimised;
                if (!minimised)
                {
                    wasCovered = covered;
                    wasPresent = present;
                }

                var now = DateTimeOffset.UtcNow;
                double? sample = null;
                if ((minimised || covered) && turns.InTurn)
                {
                    sample = cpu.Sample(handle, now);
                    if (sample is { } s) log($"cpu {s:F2} %");
                }
                else cpu.Pause();

                if (turns.Observe(present, minimised, now, sample, sendReady, covered) is { } ev)
                {
                    if (minimised && ev == "turn-start") log("sent, then minimised before the stop button showed");
                    // Covered, a button that went is the tree moving; only one still standing
                    // was ended by the CPU.
                    else if (ev == "turn-end" && sample is not null && (minimised || present))
                        log($"the answer looks done from the ChatGPT app's CPU ({sample:F2} %), {(minimised ? "minimised" : "behind another window")}");
                    post(new Signal(Source, ev, Session, null));
                }
            }
            catch (COMException e)
            {
                log($"lost the ChatGPT app's window ({e.HResult:X8}), looking again");
                window = null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Anything else would end this thread without a word, and the ChatGPT app's window would
                // go unheard until Viblyy is restarted. Said, and looked for again.
                log($"could not read the ChatGPT app's window ({e.GetType().Name}: {e.Message}), looking again");
                window = null;
                ct.WaitHandle.WaitOne(LookForWindow);
            }

            ct.WaitHandle.WaitOne(turns.Typing ? LookWhileTyping : Look);
        }
    }

    private static (IUIAutomationElement? Window, nint Handle) FindWindow(CUIAutomation8 uia, IUIAutomationCondition condition, List<string> seen)
    {
        seen.Clear();
        var candidates = uia.GetRootElement().FindAll(TreeScope.TreeScope_Children, condition);
        for (var i = 0; i < candidates.Length; i++)
        {
            var element = candidates.GetElement(i);
            var processId = element.CurrentProcessId;
            seen.Add(NameOf(processId));
            if (!IsChatGpt(processId)) continue;
            var handle = (nint)element.CurrentNativeWindowHandle;
            if (handle != 0 && IsWindowVisible(handle)) return (element, handle);
        }
        return (null, 0);
    }

    private static string NameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return $"#{processId}";
        }
    }

    private static bool IsChatGpt(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return string.Equals(process.ProcessName, ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The app's CPU, one second at a time, as a share of the whole machine, summed over the
    /// processes in the window's own folder: the measure the probe logged.
    /// </summary>
    private sealed class AppCpu
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
        private readonly Dictionary<int, bool> _isApp = [];
        private TimeSpan _lastTotal;
        private DateTimeOffset? _lastAt;

        public double? Sample(nint window, DateTimeOffset now)
        {
            if (_lastAt is { } last && now - last < Every) return null;

            var total = Total(window);
            double? share = _lastAt is { } at
                ? (total - _lastTotal).TotalMilliseconds / (now - at).TotalMilliseconds / Environment.ProcessorCount * 100
                : null;
            _lastTotal = total;
            _lastAt = now;
            return share;
        }

        public void Pause() => _lastAt = null;

        private TimeSpan Total(nint window)
        {
            GetWindowThreadProcessId(window, out var windowPid);
            var folder = Folder((int)windowPid);
            var total = TimeSpan.Zero;
            var alive = new HashSet<int>();

            foreach (var process in Process.GetProcessesByName(ProcessName))
            {
                using (process)
                {
                    alive.Add(process.Id);
                    if (!_isApp.TryGetValue(process.Id, out var app))
                        _isApp[process.Id] = app = folder is not null && Folder(process.Id) == folder;
                    if (!app) continue;
                    try { total += process.TotalProcessorTime; }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }

            foreach (var gone in _isApp.Keys.Where(id => !alive.Contains(id)).ToList())
                _isApp.Remove(gone);
            return total;
        }

        private static string? Folder(int processId)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                return Path.GetDirectoryName(process.MainModule?.FileName);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
            {
                return null;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
}
