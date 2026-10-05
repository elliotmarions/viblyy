# Claude Desktop's Code tab with a cloud session: what can be read of it from outside.
#
# A session that runs in the cloud has no hook on this machine, so Viblyy Desktop sees nothing
# of it (docs/desktop-measurement.md, "The Code tab with a cloud session"). The chat is followed
# through its stop button; the Code tab's is called "Stop" and was left to the hooks. This logs
# what that button does during a cloud session's turns, with the window in front, behind
# another one and minimised, and what in the tree tells a cloud session from a local one.
#
#   window - Claude Desktop found or lost
#   where  - front / behind (another window has focus) / minimised
#   button - "Stop", "Stop response", "Send" or "Send message" appeared, went, or turned
#            enabled or disabled. Only these four names are looked for, and only buttons.
#   read   - how long a read of the tree took and how many buttons it held, when it is the
#            slowest yet
#   cpu    - Claude Desktop's CPU per second, summed over the processes in its own folder;
#            printed only when it crosses the threshold
#   snap   - a snapshot of the controls on screen (see l and c below)
#
# Your marks, typed into this window while it runs:
#   s + Enter  - I just sent a message
#   d + Enter  - I can see the answer is done
#   t + Enter  - a Windows notification from Claude just came
#   l + Enter  - snapshot: a LOCAL Code session is open on screen now
#   c + Enter  - snapshot: a CLOUD Code session is open on screen now
#   q + Enter  - stop
#   anything else is logged as a note
#
# The snapshots write the name of every button, tab, link, menu item and combo box to a file of
# its own beside the log, and print what is in one and not the other. Names are cut at 60
# characters. They are labels, not the answer, but a label can carry a session's title or a
# file's name: read the snapshot files before you share them.
#
# Usage: powershell -File tools/measure-code-tab.ps1 [-Out path] [-CpuThreshold 5]
# Windows PowerShell 5.1 compiles the C# below, so it is kept to C# 5.

param(
    [string] $Out = (Join-Path $env:TEMP ("viblyy-code-tab-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))),
    [double] $CpuThreshold = 5
)

$ErrorActionPreference = 'Stop'

Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

public class CodeTabProbe
{
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    static readonly string[] Watched = { "Stop", "Stop response", "Send", "Send message" };

    readonly StreamWriter log;
    readonly string outPath;
    readonly double cpuThreshold;
    readonly object gate = new object();
    readonly Thread thread;
    volatile bool running = true;
    volatile string snapRequest;

    IntPtr target;
    string appDir;
    string where;
    Dictionary<string, string> buttons = new Dictionary<string, string>();
    long slowestRead;
    TimeSpan lastCpu;
    DateTime lastCpuAt;
    bool cpuHigh;
    List<string> localSnap, cloudSnap;

    CodeTabProbe(string path, double threshold)
    {
        outPath = path;
        log = new StreamWriter(path, true, new UTF8Encoding(false));
        log.AutoFlush = true;
        cpuThreshold = threshold;
        // UIA's managed client is happy on an MTA thread, and the console is busy reading marks.
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.MTA);
    }

    public static CodeTabProbe Start(string path, double threshold)
    {
        var probe = new CodeTabProbe(path, threshold);
        probe.thread.Start();
        return probe;
    }

    public void Stop()
    {
        running = false;
        thread.Join(3000);
        lock (gate) log.Dispose();
    }

    public void Mark(string what) { Write("mark", what, true); }

    /// Taken on the probe's own thread, at its next look.
    public void Snapshot(string which) { snapRequest = which; }

    void Write(string kind, string detail, bool print)
    {
        var line = string.Format("{0:HH:mm:ss.fff}  {1,-6} {2}", DateTime.Now, kind, detail);
        lock (gate)
        {
            if (!running && kind != "mark") return;
            log.WriteLine(line);
            if (print) Console.WriteLine(line);
        }
    }

    void Run()
    {
        while (running)
        {
            var started = DateTime.UtcNow;
            try { Poll(); }
            catch (Exception e)
            {
                // A tree that changes under the read throws; the next look starts over. The
                // window is kept: losing it would read as every button appearing again.
                Write("error", e.GetType().Name + ": " + e.Message, true);
            }
            var now = DateTime.UtcNow;
            if ((now - lastCpuAt).TotalMilliseconds >= 1000) SampleCpu(now);
            var rest = 400 - (int)(DateTime.UtcNow - started).TotalMilliseconds;
            if (rest > 0) Thread.Sleep(rest);
        }
    }

    static IntPtr FindClaude(out int pid)
    {
        // Claude Code is claude.exe too, but has no window of its own.
        foreach (var p in Process.GetProcessesByName("claude"))
        {
            if (p.MainWindowHandle != IntPtr.Zero && DirOf(p) != null) { pid = p.Id; return p.MainWindowHandle; }
        }
        pid = 0;
        return IntPtr.Zero;
    }

    static string DirOf(Process p)
    {
        try { return Path.GetDirectoryName(p.MainModule.FileName); } catch (Exception) { return null; }
    }

    void Poll()
    {
        if (target == IntPtr.Zero || !IsWindow(target))
        {
            int pid;
            var found = FindClaude(out pid);
            if (found != target)
            {
                target = found;
                if (found != IntPtr.Zero) appDir = DirOf(Process.GetProcessById(pid));
                buttons = new Dictionary<string, string>();
                Write("window", found == IntPtr.Zero ? "Claude Desktop not found" : string.Format("Claude Desktop, pid {0}, hwnd 0x{1:x}", pid, found.ToInt64()), true);
            }
            if (target == IntPtr.Zero) return;
        }

        var nowWhere = IsIconic(target) ? "minimised" : GetForegroundWindow() == target ? "front" : "behind";
        if (nowWhere != where)
        {
            where = nowWhere;
            Write("where", where, true);
        }

        var root = AutomationElement.FromHandle(target);
        var clock = Stopwatch.StartNew();
        var all = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        var now = new Dictionary<string, string>();
        foreach (AutomationElement b in all)
        {
            string name;
            bool enabled;
            try
            {
                name = b.Current.Name;
                enabled = b.Current.IsEnabled;
            }
            catch (ElementNotAvailableException) { continue; }
            if (!Watched.Contains(name)) continue;
            var state = enabled ? "enabled" : "disabled";
            string before;
            // Two buttons of one name: counted, so neither hides the other.
            now[name] = now.TryGetValue(name, out before) ? before + " + " + state : state;
        }
        clock.Stop();

        foreach (var name in Watched)
        {
            string was, isNow;
            buttons.TryGetValue(name, out was);
            now.TryGetValue(name, out isNow);
            if (was == isNow) continue;
            var what = isNow == null ? "gone" : was == null ? "appeared, " + isNow : isNow;
            Write("button", string.Format("\"{0}\" {1} ({2})", name, what, where), true);
        }
        buttons = now;

        if (clock.ElapsedMilliseconds > slowestRead)
        {
            slowestRead = clock.ElapsedMilliseconds;
            Write("read", string.Format("{0} ms, {1} buttons (slowest yet)", slowestRead, all.Count), false);
        }

        var which = snapRequest;
        if (which != null)
        {
            snapRequest = null;
            TakeSnapshot(root, which);
        }
    }

    void TakeSnapshot(AutomationElement root, string which)
    {
        var types = new[] { ControlType.Button, ControlType.TabItem, ControlType.Hyperlink, ControlType.MenuItem, ControlType.ComboBox };
        var condition = new OrCondition(types.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        var names = new List<string>();
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, condition))
        {
            try
            {
                var name = (e.Current.Name ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (name.Length > 60) name = name.Substring(0, 60) + "...";
                var id = e.Current.AutomationId ?? "";
                names.Add(string.Format("{0} | {1}{2}", e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""), name, id.Length > 0 ? " | id=" + id : ""));
            }
            catch (ElementNotAvailableException) { }
        }
        names = names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var file = Path.ChangeExtension(outPath, null) + "." + which + ".txt";
        File.WriteAllLines(file, names, new UTF8Encoding(false));
        Write("snap", string.Format("{0}: {1} controls, {2} ({3})", which, names.Count, file, where), true);

        if (which == "local") localSnap = names; else cloudSnap = names;
        if (localSnap == null || cloudSnap == null) return;
        foreach (var n in cloudSnap.Except(localSnap)) Write("snap", "only in cloud: " + n, true);
        foreach (var n in localSnap.Except(cloudSnap)) Write("snap", "only in local: " + n, true);
    }

    void SampleCpu(DateTime now)
    {
        // Claude Desktop only: a Claude Code session running next to it is claude.exe from
        // another folder, and would otherwise be counted as the answer.
        if (appDir == null) return;
        var total = TimeSpan.Zero;
        foreach (var p in Process.GetProcessesByName("claude"))
        {
            try { if (DirOf(p) == appDir) total += p.TotalProcessorTime; } catch (Exception) { }
        }
        if (lastCpuAt != DateTime.MinValue)
        {
            var wall = (now - lastCpuAt).TotalMilliseconds;
            var pct = (total - lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount * 100;
            var high = pct >= cpuThreshold;
            Write("cpu", string.Format("{0,5:F1} %", pct), high != cpuHigh);
            cpuHigh = high;
        }
        lastCpu = total;
        lastCpuAt = now;
    }
}
'@

$probe = [CodeTabProbe]::Start($Out, $CpuThreshold)

Write-Host "Logging to $Out"
Write-Host "s = sent, d = answer done, t = a notification came, l / c = snapshot of a local / cloud session, q = stop (each + Enter)."

while ($true) {
    $line = [Console]::ReadLine()
    if ($null -eq $line) { break }
    $key = $line.Trim().ToLowerInvariant()
    if ($key -eq 'q') { break }
    switch ($key) {
        's' { $probe.Mark('sent') }
        'd' { $probe.Mark('answer done') }
        't' { $probe.Mark('a notification from Claude came') }
        'l' { $probe.Snapshot('local') }
        'c' { $probe.Snapshot('cloud') }
        default { if ($key) { $probe.Mark("note: $key") } }
    }
}

$probe.Stop()
Write-Host "Log: $Out"
