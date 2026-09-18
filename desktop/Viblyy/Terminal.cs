using System.Runtime.InteropServices;

namespace Viblyy;

/// <summary>
/// Gives the commands a console to print in, now that the exe is a Windows program.
///
/// A Windows program started from cmd or PowerShell gets no standard handles at all, so
/// <c>viblyy hooks</c> would print into nothing. This attaches to the console of whoever
/// started it and points the missing handles at it. A handle that is already there — a pipe
/// from a hook, a file from a redirect, Git Bash's pipes — is left exactly as it is, so a
/// hook pays for three handle checks and nothing more.
///
/// The price of being a Windows program: cmd and PowerShell do not wait for one, so
/// <c>viblyy run</c> prints into a console whose prompt has already come back. That is the
/// trade against a console window flashing up at every login, and <c>run</c> is for watching,
/// not for living with.
/// </summary>
internal static class Terminal
{
    private const int StdInput = -10, StdOutput = -11, StdError = -12;
    private const int AttachParentProcess = -1;
    private const uint FileTypeUnknown = 0;
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareRead = 1, ShareWrite = 2, OpenExisting = 3;

    public static void Attach()
    {
        var inMissing = Missing(StdInput);
        var outMissing = Missing(StdOutput);
        var errMissing = Missing(StdError);
        if (!outMissing && !errMissing) return;
        if (!AttachConsole(AttachParentProcess)) return;

        if (outMissing || errMissing)
        {
            var output = Open("CONOUT$");
            if (outMissing) SetStdHandle(StdOutput, output);
            if (errMissing) SetStdHandle(StdError, output);
        }
        // Without this a command typed by hand would look redirected, and `viblyy signal`
        // would stay silent about whether anything was delivered.
        if (inMissing) SetStdHandle(StdInput, Open("CONIN$"));
    }

    private static bool Missing(int which)
    {
        var handle = GetStdHandle(which);
        return handle == 0 || handle == -1 || GetFileType(handle) == FileTypeUnknown;
    }

    private static nint Open(string device) =>
        CreateFileW(device, GenericRead | GenericWrite, ShareRead | ShareWrite, 0, OpenExisting, 0, 0);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int which);

    [DllImport("kernel32.dll")]
    private static extern bool SetStdHandle(int which, nint handle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}
