using System.Diagnostics;

namespace Viblyy.Mac;

/// <summary>
/// The ChatGPT app's Chat mode on the Mac, read from its window as the Windows ChatGptWatcher
/// reads it there: the stop button is the turn. The app's Work mode is Codex and is followed
/// through its session files on both systems (<see cref="CodexWatcher"/>); the tracker drops
/// the button's turn when the file's comes within a few seconds of it
/// (<see cref="TurnTracker.HookTwin"/>).
///
/// **Written before it was measured**, and further from its measurement than the Claude
/// Desktop watcher is. It was written for an app drawn by macOS, which the ChatGPT app for the
/// Mac was until it took Codex in: on 2026-10-19 it was Chromium (`com.openai.codex`), a web
/// page in a frame as the Windows app is, and its tree is asked for as Claude Desktop's is.
/// What is taken over from Windows — the buttons' names, the CPU's shape, a tree that stands
/// still while minimised — is still a first guess, each of them settable under
/// <c>ChatGpt.*</c> in settings.json (<see cref="WindowTuning"/>), and docs/macos.md lists
/// what the probe has to answer.
///
/// There is no cache to end a hidden answer by, as Claude Desktop has: with no window on
/// screen the CPU is all there is.
///
/// Nothing is read but the two buttons' presence (<see cref="AxButtons"/>).
/// </summary>
public sealed class ChatGptWatcher(Action<Signal> post, Action<string> log)
{
    public const string Source = CodexRollout.ChatGptSource;

    /// <summary>One session for the window, as on Windows: there is one window to read.</summary>
    public const string Session = Sources.ChatGptWindow;

    /// <summary>The app's process, and its executable's name inside <c>ChatGPT.app</c>.</summary>
    public const string ProcessName = "ChatGPT";

    /// <summary>
    /// The helpers whose CPU says an answer is being written: Chromium writes it in its
    /// renderers, and the app's own process stayed busy behind another window with nothing
    /// written (<see cref="ChatGptShapes.MacRendererCpuFor"/>). Until 2026-10-19 the CPU was
    /// read off `ChatGPT` alone, 0.05–0.6 % throughout, and no hidden answer ended.
    /// </summary>
    public const string RendererName = "Codex (Renderer)";

    /// <summary>As on Windows: a minute of the window shown without one known button, and the names are called unknown.</summary>
    public static readonly TimeSpan UnknownAfter = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan LookForApp = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SlowLook = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// No button the watcher knows has been seen in <see cref="UnknownAfter"/> of the window
    /// being shown: the app is in a language the names do not cover, or the names are not the
    /// Mac app's. Its Chat mode is then not followed; its Work mode is, through the files.
    /// </summary>
    public bool Unrecognised { get; private set; }

    public Task RunAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS()) return;

        var tuning = WindowTuning.ReadChatGpt();
        log($"reading by {tuning.Describe()}");
        // Minimised and covered by the same shape: on the Mac the renderers looked the same in
        // both, and on another Space (2026-10-19).
        var turns = new StopButtonTurns(tuning.Cpu, covered: tuning.Cpu);
        var cpuOf = new AppCpu(RendererName);
        AxApp? app = null;
        Process? process = null;
        string? bundle = null;
        bool? wasAllowed = null, wasShown = null, wasPresent = null, wasCovered = null;
        var saidCost = false;
        var lastSlow = DateTimeOffset.MinValue;
        var unknownFor = TimeSpan.Zero;
        DateTimeOffset? lastLook = null;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var wait = tuning.Look;
                try
                {
                    // The same permission as for Claude Desktop; the Claude watcher is the
                    // one that says in the log where it is given.
                    var allowed = Accessibility.Allowed;
                    if (allowed != wasAllowed)
                    {
                        log(allowed ? "allowed to read the ChatGPT app's window" : "not allowed to read the ChatGPT app's window yet");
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
                            log("the ChatGPT app closed");
                            turns.Forget();
                            app?.Dispose();
                            process.Dispose();
                            (app, process, wasShown, wasPresent, wasCovered) = (null, null, null, null, null);
                            lastLook = null;
                        }
                        (process, bundle) = MacApp.Find(ProcessName);
                        if (process is null)
                        {
                            ct.WaitHandle.WaitOne(LookForApp);
                            continue;
                        }
                        // Chromium builds its tree only when asked, and the app is Chromium
                        // since it took Codex in: unasked its tree was its frame alone, twelve
                        // elements and no button of its own. It does not take Electron's way of
                        // asking, and took VoiceOver's (2026-10-19); both are asked, for the
                        // version that takes the other.
                        app = new AxApp(process.Id);
                        var woke = app.Wake();
                        var voiceOver = app.WakeAsVoiceOver();
                        log($"following the ChatGPT app's window (pid {process.Id}, AXManualAccessibility: {Said(woke)}, AXEnhancedUserInterface: {Said(voiceOver)})");
                    }

                    var began = Stopwatch.GetTimestamp();
                    var look = app!.Look(tuning);
                    var took = Stopwatch.GetElapsedTime(began);
                    if (look is not { } seen)
                    {
                        ct.WaitHandle.WaitOne(tuning.Look);
                        continue;
                    }

                    var minimised = !seen.Shown;
                    var buttons = seen.Buttons;
                    var now = DateTimeOffset.UtcNow;

                    if (seen.Shown && !buttons.Whole)
                    {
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

                    if (seen.Shown)
                    {
                        // A button of ours seen at all: the names fit this app. None for a
                        // minute of the window being shown, and they do not. Time with no
                        // window does not count; nothing is read then.
                        var step = lastLook is { } before ? now - before : TimeSpan.Zero;
                        unknownFor = Known(buttons) ? TimeSpan.Zero : step < TimeSpan.FromSeconds(5) ? unknownFor + step : unknownFor;
                        var unknown = unknownFor >= UnknownAfter;
                        if (unknown != Unrecognised)
                        {
                            Unrecognised = unknown;
                            log(unknown
                                ? $"no button the watcher knows in {UnknownAfter.TotalSeconds:F0} s of the window being shown: the app is in another language, or these are not its names"
                                : "the ChatGPT app's buttons are known again");
                        }
                        lastLook = now;
                    }
                    else lastLook = null;

                    var covered = tuning.Covered == CoveredAs.Still && seen.Shown && ClaudeDesktopWatcher.IsBehind(process.Id, AxApp.FrontmostPid());
                    if (seen.Shown && tuning.Covered == CoveredAs.Still && covered != wasCovered)
                    {
                        log(covered ? "window behind another app" : "window in front");
                        wasCovered = covered;
                    }

                    if (seen.Shown != wasShown) log(seen.Shown ? "window shown" : "no window shown (minimised, hidden, closed, or the screen locked)");
                    if (seen.Shown && buttons.Stop != wasPresent) log(buttons.Stop ? "stop button showed" : "stop button gone");
                    wasShown = seen.Shown;
                    if (seen.Shown) wasPresent = buttons.Stop;

                    // Through the whole turn, in front too: a window covered after the answer
                    // was written is quiet from its first covered second, and the stream it
                    // ends is the one seen in front (MinimisedAnswer.SeenInFront). Logged only
                    // away from the window, where it is what decides.
                    double? cpu = null;
                    if (turns.InTurn)
                    {
                        cpu = cpuOf.Sample(bundle!, now);
                        if (cpu is { } sampled && (minimised || covered)) log($"cpu {sampled:F2} %");
                    }
                    else cpuOf.Pause();

                    if (turns.Observe(buttons.Stop, minimised, now, cpu, buttons.SendReady, covered) is { } ev)
                    {
                        if (minimised && ev == "turn-start") log("sent, then the window went before the stop button showed");
                        else if (ev == "turn-end" && cpu is not null && (minimised || buttons.Stop))
                            log($"the answer looks done from the ChatGPT app's CPU ({cpu:F2} %), {(minimised ? "with no window shown" : "behind another app")}");
                        post(new Signal(Source, ev, Session, null));
                    }

                    wait = turns.Typing ? tuning.TypingLook : tuning.Look;
                    if (took > wait) wait = took;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log($"could not read the ChatGPT app's window ({e.GetType().Name}: {e.Message}), looking again");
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

    private static string Said(int error) => error == 0 ? "accepted" : $"error {error}";

    /// <summary>Whether a look saw any button the names cover: the stop button, or a send button on or off.</summary>
    public static bool Known(ClaudeButtons buttons) => buttons.Stop || buttons.SendSeen;

    /// <summary>One look, in a line, for <c>viblyy look</c>.</summary>
    public static string Describe()
    {
        if (!OperatingSystem.IsMacOS()) return "ChatGPT app: read on macOS only";
        var (process, bundle) = MacApp.Find(ProcessName);
        if (process is null) return "ChatGPT app: not running";
        using (process)
        using (var app = new AxApp(process.Id))
        {
            var woke = app.Wake();
            var voiceOver = app.WakeAsVoiceOver();
            var tuning = WindowTuning.ReadChatGpt();
            var began = Stopwatch.GetTimestamp();
            var look = app.Look(tuning);
            var ms = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            var head = $"ChatGPT app: pid {process.Id}, {bundle}, AXManualAccessibility {Said(woke)}, AXEnhancedUserInterface {Said(voiceOver)}, reading by {tuning.Describe()}";
            if (look is not { } seen) return $"{head}; no answer in {ms:F0} ms";
            if (!seen.Shown) return $"{head}; no window shown (minimised, hidden, closed, or the screen locked)";
            var b = seen.Buttons;
            return $"{head}; {b.Nodes} elements in {ms:F0} ms{(b.Whole ? "" : ", given up on")}; stop {(b.Stop ? "yes" : "no")}, send {(b.SendReady ? "yes" : b.SendSeen ? "off" : "no")}";
        }
    }
}
