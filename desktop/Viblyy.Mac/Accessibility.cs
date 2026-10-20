using System.Runtime.InteropServices;
using System.Text;

namespace Viblyy.Mac;

/// <summary>
/// One element of another app's accessibility tree, as far as Viblyy looks at one: what kind
/// it is, what a button is called and whether it is on, and what is under it. The seam the
/// walk is tested through (<see cref="AxButtons"/>); the real one is <see cref="AxElement"/>.
/// </summary>
public interface IAxNode
{
    /// <summary>AXRole: "AXButton", "AXGroup", "AXStaticText", …</summary>
    string? Role { get; }

    /// <summary>
    /// What a control is called: AXDescription, which is where Chromium puts an aria-label,
    /// else AXTitle. Asked of buttons only; a text's label is the conversation.
    /// </summary>
    string? Label { get; }

    bool Enabled { get; }

    /// <summary>The elements under this one. They are good only until <paramref name="each"/> returns.</summary>
    void Children(Action<IAxNode> each);
}

/// <summary>
/// Whether macOS lets Viblyy read other apps' windows: System Settings → Privacy &amp; Security →
/// Accessibility. Nothing of Claude Desktop's window can be read without it, and macOS never
/// asks by itself; <see cref="Ask"/> is the one call that makes it ask.
///
/// The permission is kept per signature. An ad hoc signed build is a new app to macOS at
/// every build, so it has to be allowed again each time; a Developer ID build keeps it.
/// </summary>
public static class Accessibility
{
    public const string SettingsUrl = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility";

    public static bool Allowed => OperatingSystem.IsMacOS() && Native.AXIsProcessTrusted() != 0;

    /// <summary>
    /// macOS's own question, and Viblyy put in the list for the person to turn on. It shows
    /// once; after that the list is the only way, which is what <see cref="SettingsUrl"/> opens.
    /// </summary>
    public static bool Ask()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        var key = Native.String("AXTrustedCheckOptionPrompt");
        var options = Native.CFDictionaryCreate(0, [key], [Native.True], 1, Native.KeyCallBacks, Native.ValueCallBacks);
        try { return Native.AXIsProcessTrustedWithOptions(options) != 0; }
        finally
        {
            Native.CFRelease(options);
            Native.CFRelease(key);
        }
    }
}

/// <summary>
/// Another app, as the Accessibility API hands it out: its windows, and whether it is hidden.
/// Every call goes to that app and waits for it, so the wait is cut to a second: a busy app
/// costs one look, not the thread.
/// </summary>
internal sealed class AxApp : IDisposable
{
    private readonly nint _app;

    public AxApp(int pid)
    {
        _app = Native.AXUIElementCreateApplication(pid);
        Native.AXUIElementSetMessagingTimeout(_app, 1f);
    }

    /// <summary>
    /// Chromium, and so Electron, builds its accessibility tree only for a client that asks.
    /// Setting this attribute is how one other than VoiceOver says it is there. The AX error
    /// is returned for the log: some Electron versions answer "unsupported" and build the tree
    /// all the same.
    /// </summary>
    public int Wake() => Native.AXUIElementSetAttributeValue(_app, Native.Names.ManualAccessibility, Native.True);

    /// <summary>
    /// VoiceOver's way of asking, for a Chromium that does not take Electron's (<see cref="Wake"/>):
    /// the ChatGPT app for Mac answered AXManualAccessibility with -25205, unsupported, and this
    /// with -25208, and built its tree after this one all the same (2026-10-19: 12 elements
    /// before, 515 after). So the answer is not the test of it; the tree is.
    /// </summary>
    public int WakeAsVoiceOver() => Native.AXUIElementSetAttributeValue(_app, Native.Names.EnhancedUserInterface, Native.True);

    /// <summary>
    /// One look: whether any window is up, and the buttons in those that are. Null when the app
    /// did not answer, which is no look at all and must not be read as a window gone.
    /// A hidden app (Cmd+H) and one with every window minimised or closed are the same thing
    /// to the watcher: nothing on screen to read. So is a locked screen, where the app is not
    /// even asked: what it answers then is itself, over and over (<see cref="AxButtons.ApplicationRole"/>).
    /// </summary>
    public (bool Shown, ClaudeButtons Buttons)? Look(WindowTuning? tuning = null)
    {
        if (Native.ScreenLocked()) return (false, default);
        if (Native.BoolAttribute(_app, Native.Names.Hidden) == true) return (false, default);

        var error = Native.AXUIElementCopyAttributeValue(_app, Native.Names.Windows, out var windows);
        if (error == Native.NoValue) return (false, default);
        if (error != 0 || windows == 0) return null;
        try
        {
            if (Native.CFGetTypeID(windows) != Native.CFArrayGetTypeID()) return null;
            // A minimised window is read too when the tuning says its tree goes on moving
            // there (MinimisedAs.Read); it then counts as shown.
            var readMinimised = tuning?.Minimised == MinimisedAs.Read;
            var shown = new List<IAxNode>();
            var count = Native.CFArrayGetCount(windows);
            for (nint i = 0; i < count; i++)
            {
                var window = Native.CFArrayGetValueAtIndex(windows, i);
                var element = new AxElement(window);
                if (!AxButtons.IsWindow(element)) continue;
                if (readMinimised || Native.BoolAttribute(window, Native.Names.Minimized) != true) shown.Add(element);
            }
            return shown.Count == 0 ? (false, default) : (true, AxButtons.Look(shown, tuning: tuning));
        }
        finally
        {
            Native.CFRelease(windows);
        }
    }

    /// <summary>
    /// The app in front, the one the keyboard goes to, or null when macOS does not say. It is
    /// what "behind another window" is read from, as the foreground window is on Windows. When
    /// Accessibility does not say, the window list does (<see cref="Native.TopWindowOwner"/>):
    /// with Chrome in front it answered -25212 every second, and a ChatGPT window behind Chrome
    /// was taken for one in front (2026-10-20).
    /// </summary>
    public static int? FrontmostPid()
    {
        var system = Native.AXUIElementCreateSystemWide();
        try
        {
            Native.AXUIElementSetMessagingTimeout(system, 1f);
            if (Native.AXUIElementCopyAttributeValue(system, Native.Names.FocusedApplication, out var front) != 0 || front == 0) return Native.TopWindowOwner();
            try { return Native.AXUIElementGetPid(front, out var pid) == 0 ? pid : null; }
            finally { Native.CFRelease(front); }
        }
        finally
        {
            Native.CFRelease(system);
        }
    }

    public void Dispose() => Native.CFRelease(_app);
}

/// <summary>An element that someone else holds: the array it came out of keeps it alive.</summary>
internal sealed class AxElement(nint handle) : IAxNode
{
    public string? Role => Native.StringAttribute(handle, Native.Names.Role);

    public string? Label =>
        Native.StringAttribute(handle, Native.Names.Description) ?? Native.StringAttribute(handle, Native.Names.Title);

    // A control that does not say is on: only a button that says it is off is taken for off.
    public bool Enabled => Native.BoolAttribute(handle, Native.Names.Enabled) != false;

    public void Children(Action<IAxNode> each)
    {
        if (Native.AXUIElementCopyAttributeValue(handle, Native.Names.Children, out var children) != 0 || children == 0) return;
        try
        {
            if (Native.CFGetTypeID(children) != Native.CFArrayGetTypeID()) return;
            var count = Native.CFArrayGetCount(children);
            for (nint i = 0; i < count; i++) each(new AxElement(Native.CFArrayGetValueAtIndex(children, i)));
        }
        finally
        {
            Native.CFRelease(children);
        }
    }
}

/// <summary>
/// The Accessibility API and the little of CoreFoundation it speaks in. Called on macOS only;
/// on Windows the project compiles, and its tests go through <see cref="IAxNode"/> instead.
/// </summary>
internal static class Native
{
    private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string Libc = "libc";
    private const uint Utf8 = 0x08000100;   // kCFStringEncodingUTF8

    /// <summary>kAXErrorNoValue: the attribute is there and empty, as AXWindows is with no window.</summary>
    public const int NoValue = -25212;

    [DllImport(ApplicationServices)] public static extern byte AXIsProcessTrusted();
    [DllImport(ApplicationServices)] public static extern byte AXIsProcessTrustedWithOptions(nint options);
    [DllImport(ApplicationServices)] public static extern nint AXUIElementCreateApplication(int pid);
    [DllImport(ApplicationServices)] public static extern int AXUIElementCopyAttributeValue(nint element, nint attribute, out nint value);
    [DllImport(ApplicationServices)] public static extern int AXUIElementSetAttributeValue(nint element, nint attribute, nint value);
    [DllImport(ApplicationServices)] public static extern int AXUIElementSetMessagingTimeout(nint element, float seconds);
    [DllImport(ApplicationServices)] public static extern nint AXUIElementCreateSystemWide();
    [DllImport(ApplicationServices)] public static extern int AXUIElementGetPid(nint element, out int pid);

    [DllImport(CoreFoundation)] public static extern void CFRelease(nint cf);
    [DllImport(CoreFoundation)] public static extern nuint CFGetTypeID(nint cf);
    [DllImport(CoreFoundation)] public static extern nuint CFStringGetTypeID();
    [DllImport(CoreFoundation)] public static extern nuint CFArrayGetTypeID();
    [DllImport(CoreFoundation)] public static extern nuint CFBooleanGetTypeID();
    [DllImport(CoreFoundation)] public static extern nint CFArrayGetCount(nint array);
    [DllImport(CoreFoundation)] public static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CoreFoundation)] public static extern byte CFBooleanGetValue(nint boolean);
    [DllImport(CoreFoundation)] public static extern nint CFStringGetLength(nint text);
    [DllImport(CoreFoundation)] public static extern nint CFStringGetMaximumSizeForEncoding(nint length, uint encoding);
    [DllImport(CoreFoundation)] public static extern byte CFStringGetCString(nint text, byte[] buffer, nint size, uint encoding);
    [DllImport(CoreFoundation)] private static extern nint CFStringCreateWithCString(nint allocator, byte[] text, uint encoding);
    [DllImport(CoreFoundation)] public static extern nint CFDictionaryCreate(nint allocator, nint[] keys, nint[] values, nint count, nint keyCallBacks, nint valueCallBacks);
    [DllImport(CoreFoundation)] private static extern nint CFDictionaryGetValue(nint dictionary, nint key);
    [DllImport(CoreGraphics)] private static extern nint CGSessionCopyCurrentDictionary();

    private static readonly nint Library = NativeLibrary.Load(CoreFoundation);

    /// <summary>kCFBooleanTrue: the export is a pointer to the object.</summary>
    public static readonly nint True = Marshal.ReadIntPtr(NativeLibrary.GetExport(Library, "kCFBooleanTrue"));

    // The two callback tables are structs, and the export is the struct itself.
    public static readonly nint KeyCallBacks = NativeLibrary.GetExport(Library, "kCFTypeDictionaryKeyCallBacks");
    public static readonly nint ValueCallBacks = NativeLibrary.GetExport(Library, "kCFTypeDictionaryValueCallBacks");

    /// <summary>The attributes asked for, made once: an AX attribute's name is a CFString.</summary>
    public static class Names
    {
        public static readonly nint Role = String("AXRole");
        public static readonly nint Description = String("AXDescription");
        public static readonly nint Title = String("AXTitle");
        public static readonly nint Enabled = String("AXEnabled");
        public static readonly nint Children = String("AXChildren");
        public static readonly nint Windows = String("AXWindows");
        public static readonly nint Minimized = String("AXMinimized");
        public static readonly nint Hidden = String("AXHidden");
        public static readonly nint ManualAccessibility = String("AXManualAccessibility");
        public static readonly nint EnhancedUserInterface = String("AXEnhancedUserInterface");
        public static readonly nint FocusedApplication = String("AXFocusedApplication");
        public static readonly nint Identifier = String("AXIdentifier");
        public static readonly nint Help = String("AXHelp");
        public static readonly nint Subrole = String("AXSubrole");
    }

    private static readonly nint ScreenIsLocked = String("CGSSessionScreenIsLocked");

    /// <summary>
    /// Whether the screen is locked, from the login session's own description. The key is
    /// there only while it is: measured on a Mac, 2026-10-05, absent with the screen open and
    /// 1 with it locked. A process with no session to ask (a daemon, ssh) is not locked.
    /// </summary>
    public static bool ScreenLocked()
    {
        var session = CGSessionCopyCurrentDictionary();
        if (session == 0) return false;
        try
        {
            var value = CFDictionaryGetValue(session, ScreenIsLocked);
            if (value == 0) return false;
            return CFGetTypeID(value) != CFBooleanGetTypeID() || CFBooleanGetValue(value) != 0;
        }
        finally
        {
            CFRelease(session);
        }
    }

    [DllImport(CoreGraphics)] private static extern nint CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);
    [DllImport(CoreFoundation)] private static extern byte CFNumberGetValue(nint number, nint type, out int value);

    private const uint OnScreenOnly = 1, ExcludeDesktopElements = 16;   // kCGWindowListOption…
    private const nint SInt32Type = 3;                                  // kCFNumberSInt32Type
    private static readonly nint WindowLayer = String("kCGWindowLayer");
    private static readonly nint WindowOwnerPid = String("kCGWindowOwnerPID");

    /// <summary>
    /// The app whose window is on top, from the window list, front to back, or null when there
    /// is none. It needs no permission and reads no window's title. Layer 0 only: the menu bar,
    /// the Dock and anything floating are on others. Measured 2026-10-20, beside
    /// AXFocusedApplication once a second: the same app for ChatGPT, Finder and Terminal in
    /// front, and Google Chrome where Accessibility said nothing.
    /// </summary>
    public static int? TopWindowOwner()
    {
        var windows = CGWindowListCopyWindowInfo(OnScreenOnly | ExcludeDesktopElements, 0);
        if (windows == 0) return null;
        try
        {
            var count = CFArrayGetCount(windows);
            for (nint i = 0; i < count; i++)
            {
                var window = CFArrayGetValueAtIndex(windows, i);
                if (Int(window, WindowLayer) != 0) continue;
                return Int(window, WindowOwnerPid);
            }
            return null;
        }
        finally
        {
            CFRelease(windows);
        }

        static int? Int(nint dictionary, nint key) =>
            CFDictionaryGetValue(dictionary, key) is var number and not 0 && CFNumberGetValue(number, SInt32Type, out var value) != 0 ? value : null;
    }

    [DllImport(Libc)] private static extern int sysctlbyname(byte[] name, out int value, ref nint size, nint newValue, nint newSize);
    [DllImport(Libc)] private static extern int sysctlbyname(byte[] name, out long value, ref nint size, nint newValue, nint newSize);

    /// <summary>
    /// Whether this process is translated by Rosetta 2 (<see cref="Rosetta"/>): sysctl.proc_translated
    /// is 1 then, 0 for a native process on Apple silicon, and not there at all on an Intel Mac.
    /// Measured on an M3, 2026-10-20: 0 for arm64 and 1 for x86_64.
    /// </summary>
    public static bool Translated()
    {
        nint size = sizeof(int);
        return sysctlbyname("sysctl.proc_translated\0"u8.ToArray(), out int value, ref size, 0, 0) == 0 && value == 1;
    }

    /// <summary>
    /// The chip's ticks a second, hw.tbfrequency, or 0 when it does not say. Rosetta leaves it as
    /// it is, unlike mach_timebase_info: 24,000,000 on an M3 for arm64 and x86_64 alike (2026-10-20).
    /// </summary>
    public static long TickFrequency()
    {
        nint size = sizeof(long);
        return sysctlbyname("hw.tbfrequency\0"u8.ToArray(), out long value, ref size, 0, 0) == 0 && size == sizeof(long) ? value : 0;
    }

    /// <summary>A CFString the caller owns.</summary>
    public static nint String(string text) => CFStringCreateWithCString(0, [.. Encoding.UTF8.GetBytes(text), 0], Utf8);

    public static string? StringAttribute(nint element, nint name)
    {
        if (AXUIElementCopyAttributeValue(element, name, out var value) != 0 || value == 0) return null;
        try
        {
            if (CFGetTypeID(value) != CFStringGetTypeID()) return null;
            var length = CFStringGetLength(value);
            if (length == 0) return null;
            var size = CFStringGetMaximumSizeForEncoding(length, Utf8) + 1;
            var buffer = new byte[size];
            if (CFStringGetCString(value, buffer, size, Utf8) == 0) return null;
            var end = Array.IndexOf(buffer, (byte)0);
            return Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        }
        finally
        {
            CFRelease(value);
        }
    }

    public static bool? BoolAttribute(nint element, nint name)
    {
        if (AXUIElementCopyAttributeValue(element, name, out var value) != 0 || value == 0) return null;
        try
        {
            return CFGetTypeID(value) == CFBooleanGetTypeID() ? CFBooleanGetValue(value) != 0 : null;
        }
        finally
        {
            CFRelease(value);
        }
    }
}
