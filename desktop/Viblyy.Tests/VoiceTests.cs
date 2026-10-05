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
