namespace Viblyy;

/// <summary>One stretch of music down: from the duck to the restore, and who answered.</summary>
public sealed record Dip(DateTimeOffset Start, DateTimeOffset? End, string Who)
{
    public TimeSpan Length(DateTimeOffset now) => (End ?? now) - Start;
}

/// <summary>What today added up to, for the line under the curve.</summary>
public sealed record TodayStats(int Answers, TimeSpan Quiet);

/// <summary>
/// The level of the music over time, for the curve on the Now page and the line under it.
///
/// Built from the views the tracker already sends, not from the commands: a view says
/// whether the music is down and for whom, and the difference between two of them is a
/// duck or a restore. Nothing here touches audio or a clock of its own, so every rule is
/// tested without either.
///
/// Kept in memory only. The curve is about the last few minutes and the line about today;
/// neither is worth a file on disk, and a restart that forgets them costs nothing.
/// </summary>
public sealed class LevelHistory
{
    /// <summary>How far back the curve looks.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Longer than a day, so today's line is whole whenever the app was started.</summary>
    private static readonly TimeSpan Keep = TimeSpan.FromHours(26);

    private readonly List<Dip> _dips = [];

    public void Observe(TrackerView view, DateTimeOffset now)
    {
        var open = _dips.Count > 0 && _dips[^1].End is null ? _dips[^1] : null;

        if (view.Ducked && open is null)
            _dips.Add(new Dip(view.DuckedSince ?? now, null, WindowText.Who(view)));
        else if (!view.Ducked && open is not null)
            _dips[^1] = open with { End = now };

        _dips.RemoveAll(d => d.End is { } end && now - end > Keep);
    }

    /// <summary>The dips that reach into the curve's window, oldest first.</summary>
    public IReadOnlyList<Dip> Recent(DateTimeOffset now) =>
        _dips.Where(d => d.End is null || now - d.End.Value < Window).ToList();

    /// <summary>
    /// Today, in the given zone: every dip that started today is an answer, and the time the
    /// music spent down today is the quiet. A dip that began before midnight counts from it.
    /// </summary>
    public TodayStats Today(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var midnight = new DateTimeOffset(local.Date, local.Offset);

        var answers = 0;
        var quiet = TimeSpan.Zero;
        foreach (var d in _dips)
        {
            var end = d.End ?? now;
            if (end <= midnight) continue;
            if (d.Start >= midnight) answers++;
            quiet += end - (d.Start > midnight ? d.Start : midnight);
        }
        return new TodayStats(answers, quiet);
    }
}
