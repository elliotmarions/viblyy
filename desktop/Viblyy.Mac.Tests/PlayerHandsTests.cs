using Microsoft.Extensions.Time.Testing;
using Viblyy.Audio;

namespace Viblyy.Mac.Tests;

/// <summary>The macOS hands against players that only exist in memory.</summary>
public sealed class PlayerHandsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("viblyy-mac-").FullName;
    private readonly FakePlayers _players = new();
    private readonly List<string> _log = [];
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 9, 28, 20, 0, 0, TimeSpan.Zero));
    private int _level = 15;
    private MusicMode _mode = MusicMode.TurnDown;

    private static readonly Player Spotify = Player.All[0];
    private static readonly Player Music = Player.All[1];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private DuckJournal Journal() => new(Path.Combine(_folder, "ducks.json"));

    private PlayerHands Hands() => new(_players, Journal(), () => _level, () => _mode, _log.Add, _clock);

    [Fact]
    public async Task A_playing_player_goes_down_to_its_share_and_comes_back()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();

        await hands.DuckAsync(default);
        Assert.Equal(12, _players.Volume(Spotify));      // 15 % of 80
        Assert.Equal(["Spotify"], hands.Holding);
        Assert.Single(Journal().Load());

        await hands.RestoreAsync(default);
        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Empty(hands.Holding);
        Assert.Empty(Journal().Load());
    }

    /// <summary>
    /// The setup's last step says the music is heard before any answer: the first listed
    /// player that is playing, asked without touching it.
    /// </summary>
    [Fact]
    public async Task What_is_playing_is_asked_without_turning_anything_down()
    {
        var hands = Hands();
        Assert.Null(await hands.PlayingAsync(default));              // nothing is running

        _players.Set(Spotify, playing: false, volume: 80);
        _players.Set(Music, playing: true, volume: 60);
        Assert.Equal(Music, await hands.PlayingAsync(default));      // the one that plays, not the first listed

        _players.Set(Spotify, playing: true, volume: 80);
        Assert.Equal(Spotify, await hands.PlayingAsync(default));
        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Empty(hands.Holding);
        Assert.Empty(Journal().Load());
    }

    [Fact]
    public async Task A_duck_says_which_player_it_turned_down_for_the_window()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();
        var told = new List<Player?>();
        hands.Ducked += told.Add;

        await hands.DuckAsync(default);
        await hands.DuckAsync(default);      // already down: nothing new to say

        Assert.Equal([Spotify], told);
    }

    [Fact]
    public async Task A_duck_that_found_no_music_says_so()
    {
        _players.Set(Spotify, playing: false, volume: 80);
        var hands = Hands();
        var told = new List<Player?>();
        hands.Ducked += told.Add;

        await hands.DuckAsync(default);

        Assert.Equal([null], told);
    }

    [Fact]
    public async Task A_player_that_is_not_playing_or_not_running_is_not_touched()
    {
        _players.Set(Spotify, playing: false, volume: 80);
        var hands = Hands();

        await hands.DuckAsync(default);

        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Empty(hands.Holding);
        Assert.DoesNotContain(Music, _players.Asked);    // not running: never scripted, so never started
    }

    [Fact]
    public async Task A_volume_moved_by_hand_while_down_is_left_where_the_hand_put_it()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();
        await hands.DuckAsync(default);

        _players.Set(Spotify, playing: true, volume: 40);
        await hands.RestoreAsync(default);

        Assert.Equal(40, _players.Volume(Spotify));
        Assert.Contains(_log, l => l.Contains("moved by hand", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Spotify_reading_back_one_lower_is_still_Viblyys_volume()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();
        await hands.DuckAsync(default);

        _players.Set(Spotify, playing: true, volume: 11);
        await hands.RestoreAsync(default);

        Assert.Equal(80, _players.Volume(Spotify));
    }

    // Spotify on a Mac, 2026-10-04: one lower than it is given, except at a few levels.
    [Fact]
    public async Task A_player_that_reads_one_lower_than_it_is_given_does_not_sink_with_every_answer()
    {
        _players.ReadsOneLower = true;
        _players.Set(Spotify, playing: true, volume: 51);
        var hands = Hands();

        for (var answer = 0; answer < 3; answer++)
        {
            await hands.DuckAsync(default);
            Assert.InRange(_players.Volume(Spotify), 6, 8);
            await hands.RestoreAsync(default);
            Assert.Equal(51, _players.Volume(Spotify));
        }
        Assert.DoesNotContain(_log, l => l.Contains("it reads", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_level_the_player_reads_as_given_is_not_given_one_more()
    {
        _players.ReadsOneLower = true;
        _players.Set(Spotify, playing: true, volume: 60);
        var hands = Hands();

        await hands.DuckAsync(default);
        await hands.RestoreAsync(default);

        Assert.Equal(60, _players.Volume(Spotify));
    }

    [Fact]
    public async Task A_second_answer_does_not_go_lower()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();
        await hands.DuckAsync(default);
        await hands.DuckAsync(default);

        await hands.RestoreAsync(default);
        Assert.Equal(80, _players.Volume(Spotify));
    }

    /*
      A PLAYER THAT QUIT WHILE DOWN KEPT EVERY OTHER PLAYER UP, until 2026-10-07. A restore
      keeps such a player's record for its next start, which is right, and a duck began with
      "anything held? then the music is already down", which then was not: Spotify turned
      down and quit, Music playing at the next answer, and nothing moved, at every answer
      until Spotify was started again or Viblyy was. Found reading the code. What a second
      answer must not take lower is the player that is held, not everything else.
    */
    [Fact]
    public async Task A_player_that_quit_while_down_does_not_keep_the_others_up()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        var hands = Hands();
        await hands.DuckAsync(default);          // 80 -> 12
        _players.Quit(Spotify);
        await hands.RestoreAsync(default);       // the next send: kept for its next start
        Assert.Equal(["Spotify"], hands.Holding);

        _players.Set(Music, playing: true, volume: 60);
        var told = new List<Player?>();
        hands.Ducked += told.Add;
        await hands.DuckAsync(default);          // the next answer
        Assert.Equal(9, _players.Volume(Music));     // 15 % of 60
        Assert.Equal([Music], told);                 // the player this answer took, not the one that quit

        // Spotify comes back at the level it was left: still down, so not taken lower,
        // and the next send brings both back to where they were.
        _players.Set(Spotify, playing: true, volume: 12);
        await hands.DuckAsync(default);
        Assert.Equal(12, _players.Volume(Spotify));
        Assert.Equal([Music], told);                 // nothing new to say

        await hands.RestoreAsync(default);
        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Equal(60, _players.Volume(Music));
        Assert.Empty(hands.Holding);
        Assert.Empty(Journal().Load());
    }

    [Fact]
    public async Task Under_pause_only_what_Viblyy_paused_is_played_again()
    {
        _mode = MusicMode.Pause;
        _players.Set(Spotify, playing: true, volume: 80);
        _players.Set(Music, playing: true, volume: 50);
        var hands = Hands();
        await hands.DuckAsync(default);
        Assert.False(_players.Playing(Spotify));
        Assert.False(_players.Playing(Music));
        Assert.Empty(Journal().Load());                  // a pause is audible; it is not journalled

        _players.Set(Music, playing: true, volume: 50);  // the person started Music again themselves
        await hands.RestoreAsync(default);

        Assert.True(_players.Playing(Spotify));
        Assert.Equal(1, _players.Plays(Spotify));
        Assert.Equal(0, _players.Plays(Music));
    }

    [Fact]
    public async Task A_duck_a_crash_left_is_put_back_at_the_next_start_only_if_still_ours()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        _players.Set(Music, playing: true, volume: 60);
        var crashed = Hands();
        await crashed.DuckAsync(default);                // then the app dies: no restore

        _players.Set(Music, playing: true, volume: 30);  // Music was moved by hand meanwhile
        await Hands().RecoverAsync(default);

        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Equal(30, _players.Volume(Music));
        Assert.Empty(Journal().Load());
    }

    [Fact]
    public async Task A_player_that_is_not_running_at_the_next_start_keeps_its_record()
    {
        _players.Set(Spotify, playing: true, volume: 80);
        await Hands().DuckAsync(default);

        _players.Quit(Spotify);
        await Hands().RecoverAsync(default);
        Assert.Single(Journal().Load());

        _players.Set(Spotify, playing: false, volume: 12);
        await Hands().RecoverAsync(default);
        Assert.Equal(80, _players.Volume(Spotify));
        Assert.Empty(Journal().Load());
    }

    private sealed class FakePlayers : IPlayerScripts
    {
        private readonly Dictionary<Player, (bool Playing, int Volume, int Plays)> _state = [];
        public List<Player> Asked { get; } = [];

        /// <summary>Spotify's rounding: a level it is given reads one lower, except every twentieth.</summary>
        public bool ReadsOneLower { get; set; }

        public void Set(Player p, bool playing, int volume) =>
            _state[p] = (playing, volume, _state.TryGetValue(p, out var s) ? s.Plays : 0);

        public void Quit(Player p) => _state.Remove(p);
        public int Volume(Player p) => _state[p].Volume;
        public bool Playing(Player p) => _state[p].Playing;
        public int Plays(Player p) => _state[p].Plays;

        public bool IsRunning(Player player) => _state.ContainsKey(player);

        public Task<PlayerState?> ReadAsync(Player player, CancellationToken ct)
        {
            Asked.Add(player);
            return Task.FromResult<PlayerState?>(_state.TryGetValue(player, out var s)
                ? new PlayerState(s.Playing, !s.Playing, s.Volume)
                : null);
        }

        public Task<bool> RampAsync(Player player, int from, int to, int ms, CancellationToken ct)
        {
            Asked.Add(player);
            var s = _state[player];
            _state[player] = s with { Volume = ReadsOneLower && to % 20 != 0 ? to - 1 : to };
            return Task.FromResult(true);
        }

        public Task<bool> PauseAsync(Player player, CancellationToken ct)
        {
            var s = _state[player];
            _state[player] = s with { Playing = false };
            return Task.FromResult(true);
        }

        public Task<bool> PlayAsync(Player player, CancellationToken ct)
        {
            var s = _state[player];
            _state[player] = s with { Playing = true, Plays = s.Plays + 1 };
            return Task.FromResult(true);
        }
    }
}
