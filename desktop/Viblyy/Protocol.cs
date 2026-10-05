using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// The <c>viblyy://</c> link that the sign-in page opens to hand the code back.
///
/// Packaged, the package declares it (AppxManifest.xml, <c>windows.protocol</c>) and Windows
/// starts <c>viblyy.exe "viblyy://signin?code=…"</c>. Unpackaged — a build run from its
/// folder — nothing declares it, so it is written into HKCU at each start, pointing at this
/// exe, the way <see cref="WindowsNativeHost.Register"/> points Chrome at it. A start from a moved
/// exe moves the link with it.
///
/// A second start is what the link produces while the app is running. It leaves the code
/// for the running app (<see cref="AccountStore.LeaveCode"/>) and asks it to look
/// (<see cref="OpenRequest.Page.SignIn"/>), so the exchange and whatever it says happen in the
/// window the person is looking at.
/// </summary>
public static class Protocol
{
    private const string Key = @"Software\Classes\" + SignInLink.Scheme;

    public static void Register(string exe, Action<string> log)
    {
        if (Packaged.IsPackaged) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue("", "URL:Viblyy");
            key.SetValue("URL Protocol", "");
            using var command = key.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{exe}\" \"%1\"");
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            log($"[viblyy/account] could not register the viblyy:// link: {e.Message}");
        }
    }

    /// <summary>
    /// The link this start was opened with, if any. The arguments first — the package passes it
    /// there, as does the HKCU command — and, packaged, the activation Windows records, for a
    /// start that did not get it as an argument.
    /// </summary>
    public static string? LinkOf(string[] args)
    {
        if (SignInLink.Find(args) is { } link) return link;
        // Only a start with no arguments can be an activation that kept its link to itself.
        // Every hook runs this exe with arguments, and must not pay for a WinRT call.
        if (args.Length > 0 || !Packaged.IsPackaged) return null;
        try
        {
            return Windows.ApplicationModel.AppInstance.GetActivatedEventArgs() is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs p
                && p.Uri.Scheme.Equals(SignInLink.Scheme, StringComparison.OrdinalIgnoreCase)
                ? p.Uri.OriginalString
                : null;
        }
        catch (Exception) { return null; }
    }
}
