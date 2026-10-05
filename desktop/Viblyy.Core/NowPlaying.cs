namespace Viblyy;

/// <summary>
/// Which player the window names, when two sides tell it. The app names the program it turned
/// down (Spotify), from its own duck; the extension names the tabs it turned down (YouTube),
/// through <see cref="Signal.Music"/>. Both say something at every duck while the two are
/// linked, in no fixed order: the app's word comes after its fade, the extension's after
/// its tabs moved.
///
/// Something named is shown, whichever side named it, so with music in both places the last
/// word wins. Nothing named clears only what the same side named before: the app's duck that
/// found no program playing must not erase the YouTube the extension just named. Until
/// 2026-09-28 the window kept the last program it had ever turned down, and with YouTube
/// playing in Chrome it went on saying "Spotify" for music Viblyy never touched there.
/// </summary>
public static class NowPlaying
{
    public enum Side { Programs, Tabs }

    /// <summary>
    /// Whether a duck from <paramref name="told"/> that named nothing clears what is shown.
    /// Tabs named while the extension was linked go too once it is not: no word from it
    /// will ever take them back.
    /// </summary>
    public static bool Clears(Side shown, Side told, bool browserLinked) =>
        shown == told || (shown == Side.Tabs && !browserLinked);
}
