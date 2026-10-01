using System.ComponentModel;
using System.Diagnostics;

namespace Viblyy.Mac;

/// <summary>
/// Claude Desktop's chat and Code tab on the Mac: the Windows ClaudeDesktopWatcher, with the
/// Accessibility API where that one has UI Automation. What is seen goes to the same
/// <see cref="StopButtonTurns"/>, and a minimised answer ends from the same cache on disk
/// (<see cref="ChatCacheFiles"/>), with Claude Desktop's CPU behind it.
///
/// **Written before it was measured.** The Mac has had no measurement like D5's yet
/// (docs/macos.md, "Claude Desktop on the Mac"): the labels, what the tree does behind another
/// window or on another Space, what a look costs and how the CPU reads are the Windows
/// answers, taken over until tools/macos-probe/ax.swift has been run on a Mac. Everything it
/// sees is in the log as it changes, so the first session with a Mac can be read afterwards.
///
/// Nothing is read but the four buttons' presence. The chat's text is in the same tree, and
/// it is never asked for (<see cref="AxButtons"/>).
///
/// Its own thread: every Accessibility call waits on Claude Desktop.
/// </summary>
public sealed class ClaudeDesktopWatcher(Action<Signal> post, Action<string> log)
{
    public const string Source = Sources.ClaudeDesktop;
    public const string Session = Sources.ClaudeDesktopChat;
    public const string CodeSession = Sources.ClaudeDesktopCode;

    private static readonly TimeSpan LookForApp = TimeSpan.FromSeconds(5);

    /// <summary>A look this slow is said in the log: it is what decides how often there can be one.</summary>
    private static readonly TimeSpan SlowLook = TimeSpan.FromMilliseconds(250);

    private const string MainExecutable = "/Contents/MacOS/Claude";

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS()) return;

        // The names and numbers, the code's own unless settings.json says otherwise.
        var tuning = ClaudeDesktopTuning.Read();
        log($"reading by {tuning.Describe()}");
        var turns = new StopButtonTurns(tuning.Cpu, covered: tuning.Cpu);
        var code = new StopButtonTurns();
        var saved = new SavedAnswers();
        using var cache = new ChatCacheFiles(log);
        var cpuOf = new ClaudeCpu();
        AxApp? app = null;
        Process? process = null;
        string? bundle = null;
        bool? wasAllowed = null, wasShown = null, wasPresent = null, wasCode = null, wasCovered = null;
        var saidCost = false;
        var lastSlow = DateTimeOffset.MinValue;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var wait = tuning.Look;
                try
                {
                    var allowed = Accessibility.Allowed;
                    if (allowed != wasAllowed)
                    {
                        log(allowed
                            ? "allowed to read Claude Desktop's window"
                            : "not allowed to read Claude Desktop's window yet: System Settings → Privacy & Security → Accessibility");
                        wasAllowed = allowed;
                    }
                    if (!allowed)
                    {
                        ct.WaitHandle.WaitOne(LookForApp);
                        continue;
                    }

                    if (process is null || process.HasExited)
                    {
                        if (process is not null)
                        {
                            log("Claude Desktop closed");
                            turns.Forget();
                            code.Forget();
                            app?.Dispose();
                            process.Dispose();
                            (app, process, wasShown, wasPresent, wasCode) = (null, null, null, null, null);
                        }
                        (process, bundle) = FindClaude();
                        if (process is null)
                        {
                            ct.WaitHandle.WaitOne(LookForApp);
                            continue;
                        }
                        app = new AxApp(process.Id);
                        var woke = app.Wake();
                        log($"following Claude Desktop's chat and Code tab (pid {process.Id}, AXManualAccessibility: {(woke == 0 ? "accepted" : $"error {woke}")})");
                        // Its buttons are found by their English names. In another language
                        // nothing will be seen, and the log should say why.
                        if (ClaudeLanguage.Read() is { } locale && !ClaudeLanguage.IsEnglish(locale))
                            log($"Claude Desktop is set to {ClaudeLanguage.Name(locale)} ({locale}): its buttons are looked for by their English names and will not be found");
                    }

                    var began = Stopwatch.GetTimestamp();
                    var look = app!.Look(tuning);
                    var took = Stopwatch.GetElapsedTime(began);
                    if (look is not { } seen)
                    {
                        // Claude Desktop did not answer inside its second. No look, rather than
                        // a window taken for gone.
                        ct.WaitHandle.WaitOne(tuning.Look);
                        continue;
                    }

                    var minimised = !seen.Shown;
                    var buttons = seen.Buttons;
                    var now = DateTimeOffset.UtcNow;

                    if (seen.Shown && !buttons.Whole)
                    {
                        // Too large or too slow to finish. A button not seen in half a tree is
                        // not a button gone, so this is no look either.
                        if (now - lastSlow > TimeSpan.FromMinutes(1))
                        {
                            log($"a look was given up on after {buttons.Nodes} elements and {took.TotalMilliseconds:F0} ms");
                            lastSlow = now;
                        }
                        ct.WaitHandle.WaitOne(LookForApp);
                        continue;
                    }

                    if (seen.Shown && !saidCost)
                    {
                        log($"a look is {buttons.Nodes} elements in {took.TotalMilliseconds:F0} ms");
                        saidCost = true;
                    }
                    if (took > SlowLook && now - lastSlow > TimeSpan.FromMinutes(1))
                    {
                        log($"a slow look: {buttons.Nodes} elements in {took.TotalMilliseconds:F0} ms");
                        lastSlow = now;
                    }

                    // Behind another app's window. Only asked when the tuning says the tree may
                    // stand still there (CoveredAs.Still); otherwise covered is shown, the
                    // Windows answer for Claude Desktop.
                    var covered = tuning.Covered == CoveredAs.Still && seen.Shown && IsBehind(process.Id, AxApp.FrontmostPid());
                    if (seen.Shown && tuning.Covered == CoveredAs.Still && covered != wasCovered)
                    {
                        log(covered ? "window behind another app" : "window in front");
                        wasCovered = covered;
                    }

                    if (seen.Shown != wasShown) log(seen.Shown ? "window shown" : "no window shown (minimised, hidden or closed)");
                    if (seen.Shown && buttons.Stop != wasPresent) log(buttons.Stop ? "stop button showed" : "stop button gone");
                    if (seen.Shown && buttons.CodeStop != wasCode) log(buttons.CodeStop ? "Code tab: stop button showed" : "Code tab: stop button gone");
                    wasShown = seen.Shown;
                    if (seen.Shown)
                    {
                        wasPresent = buttons.Stop;
                        wasCode = buttons.CodeStop;
                    }

                    // The cache before the CPU, as on Windows: an answer saved is the exact end.
                    turns.CacheIsRead = cache.Working;
                    while (cache.Next() is { } finished)
                    {
                        if (!saved.Saw(finished)) continue;
                        if (turns.AnswerSaved() is { } saidEnd)
                        {
                            log("the answer was saved to Claude Desktop's cache, with no window shown");
                            post(new Signal(Source, saidEnd, Session, null));
                        }
                        else log("an answer was saved to Claude Desktop's cache");
                    }

                    double? cpu = null;
                    if ((minimised || covered) && turns.InTurn)
                    {
                        cpu = cpuOf.Sample(bundle!, now);
                        if (cpu is { } sampled) log($"cpu {sampled:F2} %");
                    }
                    else cpuOf.Pause();

                    if (turns.Observe(buttons.Stop, minimised, now, cpu, buttons.SendReady, covered) is { } ev)
                    {
                        if (minimised && ev == "turn-start") log("sent, then the window went before the stop button showed");
                        else if (minimised) log($"the answer looks done from Claude Desktop's CPU ({cpu:F2} %), with no window shown");
                        // Covered, a button that went is the tree moving; only one still standing
                        // was ended by the CPU.
                        else if (covered && ev == "turn-end" && cpu is not null && buttons.Stop)
                            log($"the answer looks done from Claude Desktop's CPU ({cpu:F2} %), behind another app");
                        post(new Signal(Source, ev, Session, null));
                    }

                    if (code.Observe(buttons.CodeStop, minimised, now, sendReady: buttons.CodeSendReady) is { } codeEv)
                    {
                        if (minimised) log("Code tab: sent, then the window went before the stop button showed");
                        post(new Signal(Source, codeEv, CodeSession, null));
                    }

                    // A look that takes long is not made more often than it takes.
                    wait = turns.Typing || code.Typing ? tuning.TypingLook : tuning.Look;
                    if (took > wait) wait = took;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Anything here would end the thread without a word, and Claude Desktop would
                    // go unheard until Viblyy is restarted. Said, and looked for again.
                    log($"could not read Claude Desktop's window ({e.GetType().Name}: {e.Message}), looking again");
                    app?.Dispose();
                    process?.Dispose();
                    (app, process) = (null, null);
                    wait = LookForApp;
                }

                ct.WaitHandle.WaitOne(wait);
            }
        }
        finally
        {
            app?.Dispose();
            process?.Dispose();
        }
    }

    /// <summary>One look, in a line, for <c>viblyy look</c>: no chat text, as everywhere.</summary>
    public static string Describe()
    {
        if (!OperatingSystem.IsMacOS()) return "Claude Desktop: read on macOS only";
        var (process, bundle) = FindClaude();
        if (process is null) return "Claude Desktop: not running";
        using (process)
        using (var app = new AxApp(process.Id))
        {
            var woke = app.Wake();
            // Chromium builds the tree a moment after it is first asked for.
            Thread.Sleep(TimeSpan.FromSeconds(2));
            var began = Stopwatch.GetTimestamp();
            var tuning = ClaudeDesktopTuning.Read();
            var look = app.Look(tuning);
            var ms = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            var head = $"Claude Desktop: pid {process.Id}, {bundle}, AXManualAccessibility {(woke == 0 ? "accepted" : $"error {woke}")}, reading by {tuning.Describe()}";
            if (look is not { } seen) return $"{head}\nlook: no answer in {ms:F0} ms";
            if (!seen.Shown) return $"{head}\nlook: no window shown (minimised, hidden or closed)";
            var b = seen.Buttons;
            return $"{head}\nlook: {b.Nodes} elements in {ms:F0} ms{(b.Whole ? "" : ", given up on")}; stop {Word(b.Stop)}, send {Word(b.SendReady)}, Code stop {Word(b.CodeStop)}, Code send {Word(b.CodeSendReady)}";
        }

        static string Word(bool there) => there ? "yes" : "no";
    }

    /// <summary>
    /// The app itself among everything called Claude: Claude Code is a <c>claude</c> too, and
    /// the app's own helpers are "Claude Helper". What tells it is where it runs from.
    /// </summary>
    private static (Process? Process, string? Bundle) FindClaude()
    {
        foreach (var candidate in Process.GetProcessesByName("Claude"))
        {
            if (BundleOf(PathOf(candidate)) is { } bundle) return (candidate, bundle);
            candidate.Dispose();
        }
        return (null, null);
    }

    /// <summary>
    /// Behind another app: something else is in front. When macOS does not say which app is in
    /// front, the window is taken for in front, so the button is read as usual.
    /// </summary>
    public static bool IsBehind(int claude, int? frontmost) => frontmost is { } front && front != claude;

    /// <summary><c>/Applications/Claude.app</c> for its main executable's path, and null for anything else.</summary>
    public static string? BundleOf(string? executable) =>
        executable is not null
        && executable.EndsWith(".app" + MainExecutable, StringComparison.Ordinal)
        ? executable[..^MainExecutable.Length]
        : null;

    /// <summary>Whether a process runs from inside the bundle: the app, its renderer, its GPU helper.</summary>
    public static bool IsInside(string bundle, string? executable) =>
        executable is not null && executable.StartsWith(bundle + "/", StringComparison.Ordinal);

    private static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { return null; }
    }

    /// <summary>
    /// Claude Desktop's CPU, one second at a time, as a share of the whole machine: the measure
    /// the Windows watcher's numbers are in (<see cref="MinimisedAnswer"/>). Summed over the
    /// processes inside the bundle, so a Claude Code working beside the chat does not count.
    /// </summary>
    private sealed class ClaudeCpu
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
        private readonly Dictionary<int, bool> _isDesktop = [];
        private TimeSpan _lastTotal;
        private DateTimeOffset? _lastAt;

        public double? Sample(string bundle, DateTimeOffset now)
        {
            if (_lastAt is { } last && now - last < Every) return null;

            var total = Total(bundle);
            double? share = _lastAt is { } at
                ? (total - _lastTotal).TotalMilliseconds / (now - at).TotalMilliseconds / Environment.ProcessorCount * 100
                : null;
            _lastTotal = total;
            _lastAt = now;
            return share;
        }

        public void Pause() => _lastAt = null;

        private TimeSpan Total(string bundle)
        {
            var total = TimeSpan.Zero;
            var alive = new HashSet<int>();

            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (!_isDesktop.TryGetValue(process.Id, out var desktop))
                        {
                            // The name first: asking every process on the machine for its path
                            // is the expensive part, and it is asked once per process.
                            desktop = process.ProcessName.StartsWith("Claude", StringComparison.Ordinal)
                                && IsInside(bundle, PathOf(process));
                            _isDesktop[process.Id] = desktop;
                        }
                        alive.Add(process.Id);
                        if (desktop) total += process.TotalProcessorTime;
                    }
                    catch (InvalidOperationException) { }   // it exited between the list and the read
                    catch (Win32Exception) { }
                    catch (NotSupportedException) { }
                }
            }

            foreach (var gone in _isDesktop.Keys.Where(id => !alive.Contains(id)).ToList())
                _isDesktop.Remove(gone);
            return total;
        }
    }
}
