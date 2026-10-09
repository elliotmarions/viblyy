namespace Viblyy.Mac.Tests;

/// <summary>What is sent to osascript and launchd, as text: the part of the macOS app that can be checked without one.</summary>
public class ScriptTests
{
    [Theory]
    [InlineData("playing,72\n", true, false, 72)]
    [InlineData("paused,15", false, true, 15)]
    [InlineData("stopped,100", false, false, 100)]
    public void A_players_answer_is_read(string output, bool playing, bool paused, int volume) =>
        Assert.Equal(new PlayerState(playing, paused, volume), OsascriptPlayers.Parse(output));

    [Theory]
    [InlineData("")]
    [InlineData("playing")]
    [InlineData("playing,loud")]
    public void Anything_else_is_no_answer(string output) => Assert.Null(OsascriptPlayers.Parse(output));

    [Fact]
    public void What_a_player_plays_is_read_a_line_each()
    {
        Assert.Equal(new PlayerTrack(true, "Night Drive", "Low Tide"), OsascriptPlayers.ParseTrack("playing\nNight Drive\nLow Tide\n"));
        // No track at all: the state alone is still an answer.
        Assert.Equal(new PlayerTrack(false, null, null), OsascriptPlayers.ParseTrack("paused\n"));
        Assert.Null(OsascriptPlayers.ParseTrack(""));

        var script = OsascriptPlayers.TrackScript(Player.All[0]);
        Assert.StartsWith("tell application \"Spotify\"", script);
        Assert.Contains("name of current track", script);
        Assert.EndsWith("end tell", script);
    }

    [Fact]
    public void A_ramp_is_one_script_that_ends_on_the_target()
    {
        var script = OsascriptPlayers.RampScript(Player.All[0], 80, 12, 900);
        var steps = script.Split('\n').Where(l => l.StartsWith("set sound volume to ", StringComparison.Ordinal)).ToList();

        Assert.StartsWith("tell application \"Spotify\"", script);
        Assert.EndsWith("end tell", script);
        Assert.Equal(9, steps.Count);
        Assert.Equal("set sound volume to 12", steps[^1]);
        Assert.DoesNotContain(",", script);              // a decimal comma would be a syntax error
    }

    [Fact]
    public void The_login_item_starts_the_app_quietly_and_escapes_its_path()
    {
        var plist = LoginItem.Plist("/Applications/Viblyy & Co.app/Contents/MacOS/viblyy");

        Assert.Contains("<string>/Applications/Viblyy &amp; Co.app/Contents/MacOS/viblyy</string>", plist);
        Assert.Contains("<string>--autostart</string>", plist);
        Assert.Contains($"<string>{LoginItem.Label}</string>", plist);
    }
}
