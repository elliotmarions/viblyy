# The ChatGPT app for Windows: what can be read of it from outside, to follow its answers.
#
# Viblyy Desktop follows Claude Desktop through its stop button, read with UI Automation, and
# through its cache on disk and its CPU while minimised (docs/desktop.md, Source 2). Nothing of
# that is known for the ChatGPT app: not its process, not what it is built with, not what its
# buttons are called. So this probe does not look for names. It logs every button that comes,
# goes or turns on or off, and the two snapshots (idle, working) show what differs while an
# answer is written. That difference is the stop button, whatever it is called.
#
#   window - the ChatGPT app found or lost: process, exe, window class, UI framework
#   where  - front / behind (another window has focus) / minimised
#   button - a button appeared, went, or turned enabled or disabled. Name cut at 40
#            characters, then its automation id if it has one
#   read   - how long a read of the tree took and how many buttons it held, when slowest yet
#   cpu    - the app's CPU per second, summed over the processes in its own folder;
#            printed when it crosses the threshold
#   file   - a file the app wrote in its data folders (the name only, never the content),
#            the way Claude Desktop's finished answers were found in its cache
#   snap   - a snapshot of the controls on screen (see i and w below)
#
# Your marks, typed into this window while it runs:
#   s + Enter  - I just sent a message
#   d + Enter  - I can see the answer is done
#   t + Enter  - a Windows notification from ChatGPT just came
#   i + Enter  - snapshot: the app is IDLE now, nothing being written
#   w + Enter  - snapshot: an answer is being WRITTEN now
#   q + Enter  - stop
#   anything else is logged as a note
#
# Privacy. The log holds times, window states, button labels and file names, never the text
# of a conversation. But the sidebar's conversations can be buttons or links, so a label can
# be a conversation's title; the snapshot files hold every label on screen. Read the log and
# the files before you share them, and cut what you would rather keep.
#
# Usage: powershell -ExecutionPolicy Bypass -File tools/measure-chatgpt-app.ps1 [-Process ChatGPT] [-Out path] [-CpuThreshold 5]
# Run it from your own PowerShell window, not from inside Claude: a program Claude starts runs
# in Claude's package, and its view of other apps' folders is not the real one.
# Windows PowerShell 5.1 compiles the C# below, so it is kept to C# 5.

param(
    [string] $Process = 'ChatGPT',
    [string] $Out = (Join-Path $env:TEMP ("viblyy-chatgpt-app-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))),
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

public class ChatGptProbe
{
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    const int MaxName = 40;

    readonly StreamWriter log;
    readonly string outPath;
    readonly string[] processNames;
    readonly double cpuThreshold;
    readonly object gate = new object();
    readonly Thread thread;
    volatile bool running = true;
    volatile bool stopping;
    volatile string snapRequest;

    IntPtr target;
    string appDir;
    string appProcess;
    string where;
    Dictionary<string, string> buttons = new Dictionary<string, string>();
    long slowestRead;
    TimeSpan lastCpu;
    DateTime lastCpuAt;
    bool cpuHigh;
    List<string> idleSnap, workingSnap;
    readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
    readonly Dictionary<string, DateTime> lastFile = new Dictionary<string, DateTime>();

    ChatGptProbe(string path, string names, double threshold)
    {
        outPath = path;
        log = new StreamWriter(path, true, new UTF8Encoding(false));
        log.AutoFlush = true;
        processNames = names.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).ToArray();
        cpuThreshold = threshold;
        // UIA's managed client is happy on an MTA thread, and the console is busy reading marks.
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.MTA);
    }

    public static ChatGptProbe Start(string path, string names, double threshold)
    {
        var probe = new ChatGptProbe(path, names, threshold);
        probe.thread.Start();
        return probe;
    }

    /// A snapshot asked for just before q is still taken and diffed: the loop ends only after it.
    public void Stop()
    {
        stopping = true;
        thread.Join(15000);
        running = false;
        foreach (var w in watchers) w.Dispose();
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
        while (!stopping || snapRequest != null)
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
            var rest = 300 - (int)(DateTime.UtcNow - started).TotalMilliseconds;
            if (rest > 0) Thread.Sleep(rest);
        }
    }

    /// By the process names given, and failing that by a window titled ChatGPT, whichever
    /// process it belongs to: the app's process name is not known before the first run.
    IntPtr FindApp(out Process found)
    {
        foreach (var name in processNames)
            foreach (var p in Process.GetProcessesByName(name))
                if (p.MainWindowHandle != IntPtr.Zero) { found = p; return p.MainWindowHandle; }

        foreach (var p in Process.GetProcesses())
        {
            string title;
            try { title = p.MainWindowTitle; } catch (Exception) { continue; }
            if (p.MainWindowHandle == IntPtr.Zero || title == null) continue;
            if (!title.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)) continue;
            // A browser tab titled ChatGPT is the extension's, not this.
            var n = p.ProcessName.ToLowerInvariant();
            if (n == "chrome" || n == "msedge" || n == "firefox" || n == "brave" || n == "opera") continue;
            found = p;
            return p.MainWindowHandle;
        }
        found = null;
        return IntPtr.Zero;
    }

    static string PathOf(Process p)
    {
        try { return p.MainModule.FileName; } catch (Exception) { return null; }
    }

    void Poll()
    {
        if (target == IntPtr.Zero || !IsWindow(target))
        {
            Process p;
            var found = FindApp(out p);
            if (found != target)
            {
                target = found;
                buttons = new Dictionary<string, string>();
                if (found == IntPtr.Zero)
                {
                    Write("window", "the ChatGPT app is not open (looked for " + string.Join(", ", processNames) + ", or a window titled ChatGPT)", true);
                }
                else
                {
                    appProcess = p.ProcessName;
                    var exe = PathOf(p);
                    appDir = exe == null ? null : Path.GetDirectoryName(exe);
                    var cls = new StringBuilder(256);
                    GetClassName(found, cls, cls.Capacity);
                    string framework = "?";
                    try { framework = AutomationElement.FromHandle(found).Current.FrameworkId; } catch (Exception) { }
                    Write("window", string.Format("pid {0}, process \"{1}\", class \"{2}\", framework \"{3}\"", p.Id, appProcess, cls, framework), true);
                    Write("window", "exe " + (exe ?? "(cannot be read)"), true);
                    WatchFolders(exe);
                }
            }
            if (target == IntPtr.Zero)
            {
                Thread.Sleep(1500);
                return;
            }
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
            string key;
            bool enabled;
            try
            {
                key = Label(b.Current.Name, b.Current.AutomationId);
                enabled = b.Current.IsEnabled;
            }
            catch (ElementNotAvailableException) { continue; }
            var state = enabled ? "enabled" : "disabled";
            string before;
            // Two buttons of one label (a copy button under every answer): counted, so a new
            // one shows as the count going up.
            now[key] = now.TryGetValue(key, out before) ? Count(before, state) : state;
        }
        clock.Stop();

        foreach (var key in buttons.Keys.Union(now.Keys).ToList())
        {
            string was, isNow;
            buttons.TryGetValue(key, out was);
            now.TryGetValue(key, out isNow);
            if (was == isNow) continue;
            var what = isNow == null ? "gone" : was == null ? "appeared, " + isNow : isNow;
            Write("button", string.Format("{0} {1} ({2})", key, what, where), true);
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

    static string Label(string name, string id)
    {
        name = (name ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (name.Length > MaxName) name = name.Substring(0, MaxName) + "...";
        return "\"" + name + "\"" + (string.IsNullOrEmpty(id) ? "" : " #" + id);
    }

    /// "enabled" twice is "2x enabled"; the states stay apart so a turn of one shows.
    static string Count(string before, string state)
    {
        var parts = before.Split(new[] { ", " }, StringSplitOptions.None).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var bare = p.Contains("x ") ? p.Substring(p.IndexOf("x ") + 2) : p;
            if (bare != state) continue;
            var n = p.Contains("x ") ? int.Parse(p.Substring(0, p.IndexOf("x "))) : 1;
            parts[i] = (n + 1) + "x " + state;
            return string.Join(", ", parts);
        }
        parts.Add(state);
        return string.Join(", ", parts);
    }

    /// The app's data folders, for the file an answer lands in. A Store app keeps them under
    /// %LOCALAPPDATA%\Packages\<family>; an installed one under %APPDATA% or %LOCALAPPDATA%.
    void WatchFolders(string exe)
    {
        foreach (var w in watchers) w.Dispose();
        watchers.Clear();

        var folders = new List<string>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var family = FamilyOf(exe);
        if (family != null) folders.Add(Path.Combine(Path.Combine(local, "Packages"), family));
        // The app is Codex: its Chromium data is in %APPDATA%\Codex and its sessions in
        // %USERPROFILE%\.codex (measured 2026-09-28).
        foreach (var name in new[] { appProcess, "ChatGPT", "OpenAI", "Codex" })
        {
            if (string.IsNullOrEmpty(name)) continue;
            folders.Add(Path.Combine(roaming, name));
            folders.Add(Path.Combine(local, name));
        }

        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));

        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                var w = new FileSystemWatcher(folder);
                w.IncludeSubdirectories = true;
                w.InternalBufferSize = 64 * 1024;
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                var root = folder;
                FileSystemEventHandler onChange = (s, e) => OnFile(root, e.FullPath, e.ChangeType.ToString().ToLowerInvariant());
                w.Created += onChange;
                w.Changed += onChange;
                w.Deleted += onChange;
                w.Renamed += (s, e) => OnFile(root, e.FullPath, "renamed");
                w.EnableRaisingEvents = true;
                watchers.Add(w);
                Write("file", "watching " + folder, true);
            }
            catch (Exception e) { Write("error", "cannot watch " + folder + ": " + e.Message, true); }
        }
        if (watchers.Count == 0) Write("file", "no data folder found to watch", true);
    }

    /// ...\WindowsApps\Name_Version_Arch__Publisher\app.exe is the family Name_Publisher.
    static string FamilyOf(string exe)
    {
        if (exe == null) return null;
        var at = exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var start = at + @"\WindowsApps\".Length;
        var end = exe.IndexOf('\\', start);
        if (end < 0) return null;
        var folder = exe.Substring(start, end - start);
        var split = folder.IndexOf("__", StringComparison.Ordinal);
        var underscore = folder.IndexOf('_');
        if (split < 0 || underscore < 0 || underscore > split) return null;
        return folder.Substring(0, underscore) + "_" + folder.Substring(split + 2);
    }

    // On the watcher's thread. The same file written many times a second is said once a second.
    void OnFile(string root, string path, string what)
    {
        var rel = path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length).TrimStart('\\') : path;
        lock (lastFile)
        {
            DateTime last;
            var now = DateTime.UtcNow;
            if (lastFile.TryGetValue(rel, out last) && (now - last).TotalMilliseconds < 1000) return;
            lastFile[rel] = now;
        }
        Write("file", what + " " + rel, false);
    }

    void TakeSnapshot(AutomationElement root, string which)
    {
        // Labels only. Text controls are left out: they are the conversation.
        var types = new[] { ControlType.Button, ControlType.TabItem, ControlType.Hyperlink, ControlType.MenuItem,
            ControlType.ComboBox, ControlType.Edit, ControlType.ProgressBar, ControlType.Image, ControlType.Group };
        var condition = new OrCondition(types.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        var names = new List<string>();
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, condition))
        {
            try
            {
                var type = e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "");
                var label = Label(e.Current.Name, e.Current.AutomationId);
                // A group with no name and no id says nothing, and there are hundreds.
                if (type == "Group" && label == "\"\"") continue;
                names.Add(string.Format("{0} | {1} | {2}", type, label, e.Current.IsEnabled ? "enabled" : "disabled"));
            }
            catch (ElementNotAvailableException) { }
        }
        names = names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var file = Path.ChangeExtension(outPath, null) + "." + which + ".txt";
        File.WriteAllLines(file, names, new UTF8Encoding(false));
        Write("snap", string.Format("{0}: {1} controls, {2} ({3})", which, names.Count, file, where), true);

        if (which == "idle") idleSnap = names; else workingSnap = names;
        if (idleSnap == null || workingSnap == null) return;
        foreach (var n in workingSnap.Except(idleSnap)) Write("snap", "only while writing: " + n, true);
        foreach (var n in idleSnap.Except(workingSnap)) Write("snap", "only while idle:    " + n, true);
    }

    void SampleCpu(DateTime now)
    {
        if (appDir == null || appProcess == null) return;
        var total = TimeSpan.Zero;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var exe = PathOf(p);
                if (exe != null && string.Equals(Path.GetDirectoryName(exe), appDir, StringComparison.OrdinalIgnoreCase)) total += p.TotalProcessorTime;
            }
            catch (Exception) { }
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

$probe = [ChatGptProbe]::Start($Out, $Process, $CpuThreshold)

Write-Host "Logging to $Out"
Write-Host "s = sent, d = answer done, t = a notification came, i / w = snapshot while idle / while writing, q = stop (each + Enter)."

while ($true) {
    $line = [Console]::ReadLine()
    if ($null -eq $line) { break }
    $key = $line.Trim().ToLowerInvariant()
    if ($key -eq 'q') { break }
    switch ($key) {
        's' { $probe.Mark('sent') }
        'd' { $probe.Mark('answer done') }
        't' { $probe.Mark('a notification from ChatGPT came') }
        'i' { $probe.Snapshot('idle') }
        'w' { $probe.Snapshot('working') }
        default { if ($key) { $probe.Mark("note: $key") } }
    }
}

$probe.Stop()
Write-Host "Log: $Out"
