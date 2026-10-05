using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// Windows' preferred languages, in order: Settings' language list, which is what Electron's
/// <c>getPreferredSystemLanguages</c> reads, and so what Claude Desktop picks its language
/// from when none was chosen in it (<see cref="ClaudeLanguage"/>). Empty if the list cannot
/// be read, and the display language then stands in.
/// </summary>
public static class WindowsLanguages
{
    public static IReadOnlyList<string> Preferred()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
        return key?.GetValue("Languages") is string[] { Length: > 0 } languages ? languages : [];
    }
}
