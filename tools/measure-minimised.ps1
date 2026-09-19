# D6b: what Claude Desktop does to the outside world while its window is minimised.
#
# The stop button stands still while the window is minimised, and the answer is announced on
# the phone rather than as a Windows toast (docs/architecture.md, D6b). This listens for the
# candidates that are left, from outside the process, and writes a timestamped log:
#
#   flash   - HSHELL_FLASH through a shell hook: the taskbar button asks for attention
#   shell   - any other shell hook message about Claude's window (redraw, activation...)
#   title   - the window title changed. Its LENGTH and a short hash are logged, never the
#             text: the title can carry the conversation's name.
#   state   - minimised / restored
#   cpu     - the Claude processes' CPU per second, summed. Not a candidate so much as a
#             rough clock for when an answer streams; logged every second to the file,
#             printed only when it crosses the threshold.
#
# Your marks, typed into this window while it runs:
#   s + Enter  - I just sent a message
#   d + Enter  - I restored the window and the answer was done (or: my phone said so)
#   q + Enter  - stop
#
# The run: start this, send a long prompt, mark it, minimise Claude at once, wait for the
# phone or for a generous minute, restore, mark. Once with Claude's own notifications off,
# once with them on.
#
# Usage: powershell -File tools/measure-minimised.ps1 [-Out path] [-CpuThreshold 5]
# Windows PowerShell 5.1 compiles the C# below, so it is kept to C# 5.

param(
    [string] $Out = (Join-Path $env:TEMP ("viblyy-minimised-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))),
    [double] $CpuThreshold = 5
)

$ErrorActionPreference = 'Stop'

Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

public class MinimisedProbe : Form
{
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    const int HSHELL_HIGHBIT = 0x8000;
    const int HSHELL_FLASH = 0x8006;

    readonly StreamWriter log;
    readonly double cpuThreshold;
    readonly object gate = new object();
    uint shellMessage;
    IntPtr target;
    int targetPid;
    string appDir;
    bool iconic;
    string titleKey;
    TimeSpan lastCpu;
    DateTime lastCpuAt;
    bool cpuHigh;

    public MinimisedProbe(string path, double threshold)
    {
        log = new StreamWriter(path, true, new UTF8Encoding(false));
        log.AutoFlush = true;
        cpuThreshold = threshold;
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;
    }

    /// The form runs its own message loop on its own STA thread; the shell hook and the
    /// WinForms timer need one, and the console is busy reading marks.
    public static MinimisedProbe Start(string path, double threshold)
    {
        MinimisedProbe probe = null;
        var ready = new System.Threading.ManualResetEvent(false);
        var thread = new System.Threading.Thread(delegate ()
        {
            probe = new MinimisedProbe(path, threshold);
            probe.HandleCreated += delegate { ready.Set(); };
            Application.Run(probe);
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.WaitOne();
        return probe;
    }

    public void Stop() { Invoke((MethodInvoker)delegate { Close(); }); }

    public void Mark(string what) { Write("mark", what, true); }

    void Write(string kind, string detail, bool print)
    {
        var line = string.Format("{0:HH:mm:ss.fff}  {1,-6} {2}", DateTime.Now, kind, detail);
        lock (gate)
        {
            log.WriteLine(line);
            if (print) Console.WriteLine(line);
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Hide();
        shellMessage = RegisterWindowMessage("SHELLHOOK");
        if (!RegisterShellHookWindow(Handle)) Write("error", "RegisterShellHookWindow failed", true);

        var timer = new Timer();
        timer.Interval = 250;
        timer.Tick += delegate { Poll(); };
        timer.Start();
        Poll();
    }

    static IntPtr FindClaude(out int pid)
    {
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

    static string Hash(string s)
    {
        using (var sha = SHA256.Create())
        {
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            return BitConverter.ToString(bytes, 0, 4).Replace("-", "").ToLowerInvariant();
        }
    }

    void Poll()
    {
        if (target == IntPtr.Zero || !IsWindow(target))
        {
            // A minimised Electron window keeps its handle, but MainWindowHandle can be zero
            // for a moment around a restore, so a lost window is looked for again, not given up.
            int pid;
            var found = FindClaude(out pid);
            if (found != target)
            {
                target = found;
                targetPid = pid;
                if (found != IntPtr.Zero) appDir = DirOf(Process.GetProcessById(pid));
                titleKey = null;
                Write("window", found == IntPtr.Zero ? "Claude Desktop not found" : string.Format("Claude Desktop, pid {0}, hwnd 0x{1:x}", pid, found.ToInt64()), true);
            }
            if (target == IntPtr.Zero) return;
        }

        var nowIconic = IsIconic(target);
        if (nowIconic != iconic)
        {
            iconic = nowIconic;
            Write("state", iconic ? "minimised" : "restored", true);
        }

        var sb = new StringBuilder(512);
        GetWindowText(target, sb, sb.Capacity);
        var title = sb.ToString();
        var key = string.Format("{0} chars, #{1}", title.Length, Hash(title));
        if (key != titleKey)
        {
            if (titleKey != null) Write("title", key, true);
            else Write("title", key + " (at start)", true);
            titleKey = key;
        }

        var now = DateTime.UtcNow;
        if ((now - lastCpuAt).TotalMilliseconds >= 1000) SampleCpu(now);
    }

    void SampleCpu(DateTime now)
    {
        // Claude Desktop only. Claude Code is claude.exe too, from another folder, and a
        // session running next to the measurement would otherwise be counted as the answer.
        var total = TimeSpan.Zero;
        if (appDir == null) return;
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

    protected override void WndProc(ref Message m)
    {
        if (shellMessage != 0 && m.Msg == (int)shellMessage && m.LParam == target && target != IntPtr.Zero)
        {
            var code = m.WParam.ToInt32();
            if (code == HSHELL_FLASH) Write("flash", "the taskbar button asks for attention", true);
            else Write("shell", ShellName(code), true);
        }
        base.WndProc(ref m);
    }

    static string ShellName(int code)
    {
        switch (code & ~HSHELL_HIGHBIT)
        {
            case 1: return "window created";
            case 2: return "window destroyed";
            case 4: return (code & HSHELL_HIGHBIT) != 0 ? "activated (rude)" : "activated";
            case 6: return "redraw (title or icon)";
            case 13: return "replaced";
            case 16: return "monitor changed";
            default: return string.Format("code 0x{0:x}", code);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        DeregisterShellHookWindow(Handle);
        log.Dispose();
        base.OnFormClosed(e);
    }
}
'@

$probe = [MinimisedProbe]::Start($Out, $CpuThreshold)

Write-Host "Logging to $Out"
Write-Host "Type s + Enter when you send, d + Enter when the answer is done, q + Enter to stop."

while ($true) {
    $line = [Console]::ReadLine()
    if ($null -eq $line) { break }
    $key = $line.Trim().ToLowerInvariant()
    switch ($key) {
        's' { $probe.Mark('sent') }
        'd' { $probe.Mark('answer done') }
        'q' { break }
        default { if ($key) { $probe.Mark("note: $key") } }
    }
    if ($key -eq 'q') { break }
}

$probe.Stop()
Write-Host "Log: $Out"
