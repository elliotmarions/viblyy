using Viblyy.Audio;

namespace Viblyy.Tests;

/// <summary>
/// Which of Windows' media sessions is the browser's, for the one case a browser is asked
/// what it plays: it plays with no extension linked, and the window names it.
/// </summary>
public class BrowserSessionTests
{
    [Theory]
    // A plain tab: the AppId is the browser's own name (measured for Chrome, 2026-08-15).
    [InlineData("Chrome", "chrome", true)]
    [InlineData("MSEdge", "msedge", true)]
    // A web app installed from Chrome, in a profile.
    [InlineData("Chrome._crx_pjibgdaldikeohf.UserData.Profile1", "chrome", true)]
    // Another browser's session is not this one's.
    [InlineData("MSEdge", "chrome", false)]
    // A program's session is never a browser's, whatever is asked.
    [InlineData("Spotify.exe", "chrome", false)]
    [InlineData("Spotify.exe", "Spotify", false)]
    // No process name, nothing matches.
    [InlineData("Chrome", "", false)]
    public void A_browsers_session_is_its_own(string appId, string process, bool expected) =>
        Assert.Equal(expected, MediaSession.IsBrowserSessionOf(appId, process));
}
