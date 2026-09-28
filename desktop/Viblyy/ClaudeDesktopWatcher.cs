using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace Viblyy;

/// <summary>
/// Source 2 of the desktop plan, for Claude Desktop's chat: reads the chat's stop button
/// through UI Automation and hands what it sees to <see cref="StopButtonTurns"/>. Step D6a.
///
/// The Code tab's stop button is read in the same look, for Claude Code sessions that run in
/// the cloud (<see cref="CodeSession"/>), where no hook runs on this machine.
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
///
/// While the window is minimised mid-turn the tree stands still. The end is then read from
/// the chat's cache on disk, where a finished answer is saved (D6b, <see cref="ChatCache"/>),
/// and failing that off Claude Desktop's CPU (<see cref="MinimisedAnswer"/>): once a second, summed
/// over the processes in Claude Desktop's own folder. Claude Code is claude.exe too, from
/// another folder, and a session working next to the chat would otherwise hold the plateau up.
/// </summary>
public sealed class ClaudeDesktopWatcher(Action<Signal> post, Action<string> log)
{
    public const string Source = Sources.ClaudeDesktop;

    /// <summary>
    /// One conversation, not one per chat. The chat has no id to read from outside, and there
    /// is one window to look at, so everything it says is one session to the tracker.
    /// </summary>
    public const string Session = Sources.ClaudeDesktopChat;

    /// <summary>
    /// The chat's stop button, as measured. A Swedish label has not been measured; a label
    /// that is guessed is one that dies quietly.
    /// </summary>
    public static readonly string[] StopLabels = ["Stop response"];

    /// <summary>
    /// The Code tab, one session to the tracker as the chat is. What it follows is a session in
    /// the cloud: no hook runs on this machine for one, so its button is all there is. A local
    /// session in the tab has hooks too, and the tracker drops the tab's turn when the hooks
    /// say the same (<see cref="TurnTracker.HookTwin"/>).
    /// </summary>
    public const string CodeSession = Sources.ClaudeDesktopCode;

    /// <summary>
    /// The Code tab's stop and send buttons, as measured 2026-09-27 with a cloud session
    /// (tools/measure-code-tab.ps1): "Stop" showed at the send and went at the end, with the
    /// window in front and behind another one, and stood still while it was minimised, as the
    /// chat's does. "Send" is on while there is text in the box.
    /// </summary>
    public const string CodeStopLabel = "Stop";
    public const string CodeSendLabel = "Send";

    /// <summary>
    /// The chat's send button, as measured 2026-09-21: on while there is text in the box, off
    /// from the moment of the send. The Code tab's is <see cref="CodeSendLabel"/>.
    /// </summary>
    public const string SendLabel = "Send message";

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// While someone types. The stop button shows 0.34 s after a send, and a window minimised
    /// right after hid it within 0.12 s — a look every half second saw neither.
    /// </summary>
    private static readonly TimeSpan LookWhileTyping = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LookForWindow = TimeSpan.FromSeconds(5);

    private const int ButtonControlType = 50000; // UIA_ButtonControlTypeId
    private const int ClassNameProperty = 30012; // UIA_ClassNamePropertyId
    private const int ControlTypeProperty = 30003; // UIA_ControlTypePropertyId
    private const int NameProperty = 30005; // UIA_NamePropertyId

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // Setting up UI Automation can fail too: on 2026-09-28 the ChatGPT watcher's twin threw
    // E_FAIL there at a start, died before its first log line, and the fault only surfaced at
    // Quit. The loop below catches what the look throws; this catches what comes before it.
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
            uia.CreateOrConditionFromArray(StopLabels.Append(SendLabel).Append(CodeStopLabel).Append(CodeSendLabel)
                .Select(l => uia.CreatePropertyCondition(NameProperty, l)).ToArray()));

        var turns = new StopButtonTurns();
        // The Code tab has neither the chat's cache nor a usable CPU: the app works at 3-5 %
        // idle and 10-30 % through a cloud turn (2026-09-27), with nothing that marks the end.
        // Minimised, its turn is left to end quietly when the window is back.
        var code = new StopButtonTurns();
        var claudeCpu = new ClaudeCpu();
        var saved = new SavedAnswers();
        using var cache = new CacheFiles(log);
        IUIAutomationElement? window = null;
        nint handle = 0;
        bool? wasPresent = null, wasMinimised = null, wasCode = null;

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
                        code.Forget();
                    }
                    (window, handle) = FindWindow(uia, windowCondition);
                    if (window is null)
                    {
                        ct.WaitHandle.WaitOne(LookForWindow);
                        continue;
                    }
                    log("following Claude Desktop's chat and Code tab");
                }

                var minimised = IsIconic(handle);
                // A minimised window's tree is standing still; asking it costs Claude CPU for
                // an answer that is known to be stale.
                var present = false;
                var sendReady = false;
                var codePresent = false;
                var codeSendReady = false;
                if (!minimised)
                {
                    var buttons = window.FindAll(TreeScope.TreeScope_Descendants, buttonCondition);
                    for (var i = 0; i < buttons.Length; i++)
                    {
                        var button = buttons.GetElement(i);
                        switch (button.CurrentName)
                        {
                            case SendLabel: sendReady |= button.CurrentIsEnabled != 0; break;
                            case CodeSendLabel: codeSendReady |= button.CurrentIsEnabled != 0; break;
                            case CodeStopLabel: codePresent = true; break;
                            default: present = true; break;
                        }
                    }
                }

                // What the watcher sees, as it changes, so a live test can be read afterwards:
                // a turn that never started is a button that never showed.
                if (minimised != wasMinimised) log(minimised ? "window minimised" : "window shown");
                if (!minimised && present != wasPresent) log(present ? "stop button showed" : "stop button gone");
                if (!minimised && codePresent != wasCode) log(codePresent ? "Code tab: stop button showed" : "Code tab: stop button gone");
                wasMinimised = minimised;
                if (!minimised)
                {
                    wasPresent = present;
                    wasCode = codePresent;
                }

                // The cache before the CPU: an answer saved is the exact end, and it can take
                // the turn before the CPU has anything to say.
                turns.CacheIsRead = cache.Working;
                while (cache.Next() is { } finished)
                {
                    if (!saved.Saw(finished)) continue;
                    if (turns.AnswerSaved() is { } saidEnd)
                    {
                        log("the answer was saved to Claude Desktop's cache, minimised");
                        post(new Signal(Source, saidEnd, Session, null));
                    }
                    else log("an answer was saved to Claude Desktop's cache");
                }

                var now = DateTimeOffset.UtcNow;
                double? cpu = null;
                if (minimised && turns.InTurn)
                {
                    cpu = claudeCpu.Sample(handle, now);
                    if (cpu is { } sampled) log($"cpu {sampled:F2} %");
                }
                else claudeCpu.Pause();

                if (turns.Observe(present, minimised, now, cpu, sendReady) is { } ev)
                {
                    // Every turn taken while minimised is written down: the tree is not saying
                    // it, and the log is how a wrong one gets noticed.
                    if (minimised && ev == "turn-start") log("sent, then minimised before the stop button showed");
                    else if (minimised) log($"the answer looks done from Claude Desktop's CPU ({cpu:F2} %), minimised");
                    post(new Signal(Source, ev, Session, null));
                }

                if (code.Observe(codePresent, minimised, now, sendReady: codeSendReady) is { } codeEv)
                {
                    if (minimised) log("Code tab: sent, then minimised before the stop button showed");
                    post(new Signal(Source, codeEv, CodeSession, null));
                }
            }
            catch (COMException e)
            {
                // The window went away between two calls, or Chromium rebuilt its tree. Look
                // for the window again rather than trusting the element.
                log($"lost Claude Desktop's window ({e.HResult:X8}), looking again");
                window = null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Anything else would end this thread without a word, and Claude Desktop's window would
                // go unheard until Viblyy is restarted. Said, and looked for again.
                log($"could not read Claude Desktop's window ({e.GetType().Name}: {e.Message}), looking again");
                window = null;
                ct.WaitHandle.WaitOne(LookForWindow);
            }

            ct.WaitHandle.WaitOne(turns.Typing || code.Typing ? LookWhileTyping : Look);
        }
    }

    // The top-level Chromium window that belongs to claude.exe. Claude Desktop is Electron,
    // so its class is Chromium's; the process is what tells it from a browser.
    internal static (IUIAutomationElement? Window, nint Handle) FindWindow(CUIAutomation8 uia, IUIAutomationCondition condition)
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
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Every new file in Claude Desktop's cache folder, read as it lands, into the finished
    /// answers it holds (<see cref="ChatCache"/>). The first is the newest file already there,
    /// so an answer saved before anything moved is not taken for a new one. A file that cannot
    /// be read — gone before it was, or not the format — is skipped, and said once.
    /// </summary>
    private sealed class CacheFiles : IDisposable
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<IReadOnlySet<string>> _read = new();
        private readonly Action<string> _log;
        private readonly FileSystemWatcher? _watcher;
        private int _failed;

        public CacheFiles(Action<string> log)
        {
            _log = log;
            var folder = ChatCache.Folder;
            if (!Directory.Exists(folder))
            {
                log($"no chat cache at {folder}; minimised answers end on the CPU alone");
                return;
            }
            var newest = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (newest is not null) Read(newest.FullName);

            _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
            _watcher.Created += (_, e) => Read(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }

        public IReadOnlySet<string>? Next() => _read.TryDequeue(out var finished) ? finished : null;

        /// <summary>
        /// Watching, and the last file read was in the format. One that was not, and the CPU
        /// goes back to ending answers on its own.
        /// </summary>
        public bool Working => _watcher is not null && _lastRead;

        private volatile bool _lastRead;

        // On the watcher's thread. Chromium writes the file in a few pieces; it is read once
        // its size has held for 50 ms.
        private void Read(string path)
        {
            try
            {
                long last = -1;
                for (var attempt = 0; attempt < 40; attempt++)
                {
                    var size = new FileInfo(path).Length;
                    if (size > 0 && size == last)
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var bytes = new byte[stream.Length];
                        stream.ReadExactly(bytes);
                        if (ChatCache.FinishedAnswers(bytes) is { } finished)
                        {
                            _lastRead = true;
                            _read.Enqueue(finished);
                        }
                        else
                        {
                            _lastRead = false;
                            if (Interlocked.Exchange(ref _failed, 1) == 0) _log("a chat cache file was not in the expected format");
                        }
                        return;
                    }
                    last = size;
                    Thread.Sleep(50);
                }
            }
            catch (IOException) { }                 // replaced before it was read
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose() => _watcher?.Dispose();
    }

    /// <summary>
    /// Claude Desktop's CPU, one second at a time, as a share of the whole machine — the same
    /// measure tools/measure-minimised.ps1 logged the plateau in.
    /// </summary>
    private sealed class ClaudeCpu
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
        private readonly Dictionary<int, bool> _isDesktop = [];
        private TimeSpan _lastTotal;
        private DateTimeOffset? _lastAt;

        /// <summary>The share since the last sample, once a second has passed; null in between.</summary>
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

        /// <summary>Not measuring: the next sample starts a fresh second rather than averaging over the gap.</summary>
        public void Pause() => _lastAt = null;

        private TimeSpan Total(nint window)
        {
            GetWindowThreadProcessId(window, out var windowPid);
            var folder = Folder((int)windowPid);
            var total = TimeSpan.Zero;
            var alive = new HashSet<int>();

            foreach (var process in Process.GetProcessesByName("claude"))
            {
                using (process)
                {
                    alive.Add(process.Id);
                    if (!_isDesktop.TryGetValue(process.Id, out var desktop))
                        _isDesktop[process.Id] = desktop = folder is not null && Folder(process.Id) == folder;
                    if (!desktop) continue;
                    try { total += process.TotalProcessorTime; }
                    catch (InvalidOperationException) { }   // it exited between the list and the read
                    catch (Win32Exception) { }
                }
            }

            foreach (var gone in _isDesktop.Keys.Where(id => !alive.Contains(id)).ToList())
                _isDesktop.Remove(gone);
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
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
}
