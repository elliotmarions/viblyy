using System.Runtime.InteropServices;

namespace Viblyy;

/// <summary>
/// Ctrl+Alt+Shift+M, anywhere in Windows: the music back up now, without finding the icon or
/// opening the window first (Elliot's choice, 2026-09-28; fixed, not a setting). Ctrl+Alt+M was
/// tried first and was already held on his PC by another app (error 1409), and it is Word's
/// Insert Comment besides; the Shift keeps it clear of both.
///
/// Windows hands a hotkey to one app only. When another already holds these keys the
/// registration fails, and Viblyy says so in the log and leaves the keys to that app;
/// <see cref="Registered"/> is false and the menu shows no keys beside the command.
/// </summary>
internal sealed class Hotkey : NativeWindow, IDisposable
{
    /// <summary>How the keys are written beside the command, as Windows' own menus write them.</summary>
    public const string Keys = "Ctrl+Alt+Shift+M";

    private const int Id = 1;
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000;
    private const uint VkM = 0x4D;

    private readonly Action _pressed;

    public bool Registered { get; }

    /// <summary>On the UI thread: the keys arrive as a message to a window of its own.</summary>
    public Hotkey(Action pressed, Action<string> log)
    {
        _pressed = pressed;
        CreateHandle(new CreateParams());
        // No repeat: a held key brings the music back up once, not thirty times a second.
        Registered = RegisterHotKey(Handle, Id, ModControl | ModAlt | ModShift | ModNoRepeat, VkM);
        log(Registered
            ? $"[viblyy] {Keys} brings the music back up"
            : $"[viblyy] {Keys} is taken by another app (error {Marshal.GetLastWin32Error()}): the music comes back up from the icon or the window only");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam == Id) _pressed();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        if (Registered) UnregisterHotKey(Handle, Id);
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
}
