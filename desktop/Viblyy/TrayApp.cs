namespace Viblyy;

/// <summary>
/// Viblyy as a person meets it: an icon in the notification area, and a menu with the few
/// things there are to decide. The app behind it is <see cref="AppHost"/>, the same one
/// <c>viblyy run</c> puts in a console.
///
/// The host runs on the thread pool and reports here through <see cref="TrackerView"/>
/// copies. Everything that touches a control is marshalled onto this thread first; the
/// menu is rebuilt from the latest copy each time it opens, so it is never stale and never
/// read across threads.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly string _exe;
    private readonly NotifyIcon _icon;
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _stop = new();
    private readonly AppHost _host;
    private readonly Task _running;
    private readonly LogFile _log = new();
    private volatile TrackerView _view = TrackerView.Empty;
    private bool _quitting;

    private TrayApp(string exe, string pipeName, bool greet)
    {
        _exe = exe;
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("the tray needs a UI thread");

        var menu = new ContextMenuStrip();
        menu.Opening += (_, e) => { Fill(menu); e.Cancel = false; };

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = TrayText.Tooltip(_view),
            ContextMenuStrip = menu,
            Visible = true,
        };

        var file = _log;
        file.Write($"viblyy started from {exe}{(Packaged.IsPackaged ? " (packaged)" : "")}");
        _host = new AppHost(
            log: file.Write,
            onSignal: s => file.Write(LogFile.Line(s)),
            onCommand: c =>
            {
                file.Write(LogFile.Line(c));
                if (c.Kind == CommandKind.Notice) OnUi(() => Tell(c.Reason));
            },
            onChanged: v => { _view = v; OnUi(() => _icon.Text = TrayText.Tooltip(v)); });

        _running = Task.Run(() => _host.RunAsync(pipeName, _stop.Token));
        _ = WatchAsync();

        // Windows 11 puts a new icon in the overflow, where nobody finds it. Said once per
        // start by hand; a start with Windows is not the moment to announce anything.
        if (greet)
            Tell("Viblyy is running. The music goes down when Claude Code answers and comes back when you send. Right-click the icon for settings.");
    }

    /// <summary>The tray's thread, from the icon to the last restore. STA, as WinForms and the clipboard require.</summary>
    public static int Run(string exe, string pipeName, bool greet)
    {
        var exit = 0;
        var thread = new Thread(() =>
        {
            ApplicationConfiguration.Initialize();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var app = new TrayApp(exe, pipeName, greet);
            Application.Run(app);
            exit = app._exitCode;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return exit;
    }

    private int _exitCode;

    private void Fill(ContextMenuStrip menu)
    {
        var view = _view;
        menu.Items.Clear();

        menu.Items.Add(new ToolStripMenuItem(TrayText.Status(view)) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());

        // Which sessions move the music. All of them is the default (docs/desktop.md,
        // "Several sessions at once"); one is the counterpart of the extension's locked tab.
        var sessions = new ToolStripMenuItem("Follow");
        var all = new ToolStripMenuItem("Every session") { Checked = view.LockedTo is null };
        all.Click += (_, _) => _host.Unlock();
        sessions.DropDownItems.Add(all);
        if (view.Sessions.Count == 0)
        {
            sessions.DropDownItems.Add(new ToolStripMenuItem("No Claude session yet") { Enabled = false });
        }
        else
        {
            sessions.DropDownItems.Add(new ToolStripSeparator());
            foreach (var s in view.Sessions)
            {
                var key = s.Key;
                var item = new ToolStripMenuItem($"Only {TrayText.Label(s)}") { Checked = view.LockedTo == key };
                item.Click += (_, _) => _host.Lock(key);
                sessions.DropDownItems.Add(item);
            }
        }
        menu.Items.Add(sessions);

        var autostart = new ToolStripMenuItem("Start with Windows") { Checked = Autostart.IsOn(_exe) };
        autostart.Click += (_, _) =>
        {
            try { if (Autostart.Set(!autostart.Checked, _exe) is { } refused) Tell(refused); }
            catch (Exception e) { Tell($"Could not change Start with Windows: {e.Message}"); }
        };
        menu.Items.Add(autostart);

        var hooks = new ToolStripMenuItem("Copy the Claude Code hooks");
        hooks.Click += (_, _) =>
        {
            Clipboard.SetText(ClaudeCodeHooks.Settings(Packaged.HookCommandPath(_exe)));
            Tell("Copied. Add the \"hooks\" block to ~/.claude/settings.json, next to any hooks already there.");
        };
        menu.Items.Add(hooks);

        var log = new ToolStripMenuItem("Open the log");
        log.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_log.FilePath) { UseShellExecute = true }); }
            catch (Exception e) { Tell($"Could not open the log: {e.Message}"); }
        };
        menu.Items.Add(log);

        menu.Items.Add(new ToolStripSeparator());
        var quit = new ToolStripMenuItem("Quit Viblyy");
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);
    }

    // Quitting waits for the host, because the host's last act is putting the music back.
    // The icon stays until then: an app that vanishes while the music is still down looks
    // like one that forgot it.
    private void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _stop.Cancel();
    }

    private async Task WatchAsync()
    {
        try
        {
            await _running;
        }
        catch (Exception e)
        {
            _exitCode = 1;
            MessageBox.Show($"Viblyy stopped: {e.Message}", "Viblyy", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        _icon.Visible = false;
        ExitThread();
    }

    private void Tell(string text) => _icon.ShowBalloonTip(5000, "Viblyy", text, ToolTipIcon.None);

    private void OnUi(Action action) => _ui.Post(_ => action(), null);

    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("viblyy.ico")
            ?? throw new InvalidOperationException("viblyy.ico is not embedded");
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Dispose();
            _stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
