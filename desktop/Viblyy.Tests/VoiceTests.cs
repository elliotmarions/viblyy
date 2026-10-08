using Viblyy.Audio;

namespace Viblyy.Tests;

/// <summary>
/// A call is never turned down. Found 2026-09-27: a Discord call went quiet with the music
/// every time Claude answered.
/// </summary>
public class VoiceTests
{
    private static AudioSource Playing(string process) => new()
    {
        ProcessId = 42,
        ProcessName = process,
        DeviceName = "Speakers",
        Volume = 1f,
        Muted = false,
        Peak = 0.3f,
        Active = true,
        DisplayName = "",
        SessionIdentifier = "",
        State = "Active",
        IsSystemSounds = false,
        NameResolved = true,
        IsBrowser = process == "chrome",
    };

    [Theory]
    [InlineData("Discord")]
    [InlineData("discord")]
    [InlineData("DiscordPTB")]
    [InlineData("ms-teams")]
    [InlineData("Zoom")]
    [InlineData("Slack")]
    [InlineData("WhatsApp")]
    public void A_call_is_left_alone(string process)
    {
        var call = Playing(process);
        Assert.True(call.IsPlaying);
        Assert.True(call.IsVoice);
        Assert.False(call.IsDuckable);
    }

    [Theory]
    [InlineData("Spotify")]
    [InlineData("foobar2000")]
    [InlineData("vlc")]
    public void Music_is_turned_down(string process) => Assert.True(Playing(process).IsDuckable);

    /// <summary>
    /// What the setup's last step names as playing, before any answer: the loudest of what
    /// could be turned down. Never a call, and a browser only while the extension is linked.
    /// </summary>
    [Fact]
    public void What_is_playing_is_the_loudest_that_could_be_turned_down()
    {
        var call = Playing("Discord") with { Peak = 0.9f };
        var tab = Playing("chrome") with { Peak = 0.6f };
        var music = Playing("Spotify");
        var silent = Playing("vlc") with { Peak = 0f };

        Assert.Equal("Spotify", AudioSource.Loudest([call, tab, music, silent], tabs: false)?.ProcessName);
        Assert.Equal("chrome", AudioSource.Loudest([call, tab, music, silent], tabs: true)?.ProcessName);
        Assert.Null(AudioSource.Loudest([call, tab, silent], tabs: false));
        Assert.Null(AudioSource.Loudest([], tabs: true));
        // Not known yet is not "nothing is playing", and still nothing to name.
        Assert.Null(AudioSource.Loudest(null, tabs: true));
    }

    [Fact]
    public void A_browser_is_still_the_extensions() => Assert.False(Playing("chrome").IsDuckable);

    [Theory]
    [InlineData("com.squirrel.Discord.Discord")]
    [InlineData("Discord.exe")]
    [InlineData("MSTeams_8wekyb3d8bbwe!MSTeams")]
    [InlineData("Zoom.exe")]
    public void Pause_mode_does_not_pause_a_call(string appId) => Assert.True(MediaSession.IsVoiceId(appId));

    [Theory]
    [InlineData("Spotify.exe")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic")]
    public void Pause_mode_still_pauses_music(string appId) => Assert.False(MediaSession.IsVoiceId(appId));
}
