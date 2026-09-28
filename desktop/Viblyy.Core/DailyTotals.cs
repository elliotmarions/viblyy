using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Viblyy;

/// <summary>One day's answers and the minutes of quiet they gave.</summary>
public sealed record DayTotal(int Answers, TimeSpan Quiet);

/// <summary>
/// What each day added up to, for the numbers at the top of the Now page: answers today,
/// quiet today, and days in a row. Kept in <c>stats.json</c> in the app's own folder, next to
/// the log, so a restart does not forget them the way the curve does.
///
/// Counts only, one line a day: no folder names, no times of day, no conversations. That is
/// all the numbers need, and it is what the privacy policy promises. A year is kept; older
/// days are dropped, since no number on the page reaches back that far.
///
/// An answer is counted when the music comes back up, on the day it went down: an answer
/// that is still holding the music is added to today by <see cref="Today"/> instead.
/// </summary>
public sealed class DailyTotals
{
    public const string FileName = "stats.json";
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(400);

    private readonly string? _path;
    private readonly SortedDictionary<DateOnly, DayTotal> _days = [];

    /// <summary>Kept in memory only, for tests and for a folder that cannot be written.</summary>
    public DailyTotals() { }

    private DailyTotals(string path) => _path = path;

    /// <summary>Reads the file if there is one. A broken file starts the numbers over rather than stopping the app.</summary>
    public static DailyTotals Load(string folder)
    {
        var totals = new DailyTotals(Path.Combine(folder, FileName));
        try
        {
            if (File.Exists(totals._path) && JsonNode.Parse(File.ReadAllText(totals._path!))?["days"] is JsonObject days)
                foreach (var (key, value) in days)
                    if (DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                        && value is JsonObject entry)
                        totals._days[day] = new DayTotal(
                            entry["answers"]?.GetValue<int>() ?? 0,
                            TimeSpan.FromSeconds(entry["quietSeconds"]?.GetValue<double>() ?? 0));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            totals._days.Clear();
        }
        return totals;
    }

    public DayTotal On(DateOnly day) => _days.GetValueOrDefault(day) ?? new DayTotal(0, TimeSpan.Zero);

    public int AllAnswers => _days.Values.Sum(d => d.Answers);

    /// <summary>An answer whose dip has ended: one more answer, and its quiet, on the day it began.</summary>
    public void Add(DateOnly day, TimeSpan quiet)
    {
        var was = On(day);
        _days[day] = new DayTotal(was.Answers + 1, was.Quiet + (quiet > TimeSpan.Zero ? quiet : TimeSpan.Zero));
        foreach (var old in _days.Keys.Where(d => d < day.AddDays(-(int)KeepFor.TotalDays)).ToList()) _days.Remove(old);
        Save();
    }

    /// <summary>Today as the page shows it: what ended today, and the dip still holding the music if it began today.</summary>
    public DayTotal Today(DateOnly today, Dip? open, DateTimeOffset now, TimeZoneInfo zone)
    {
        var total = On(today);
        if (open is null || open.End is not null) return total;
        var start = TimeZoneInfo.ConvertTime(open.Start, zone);
        if (DateOnly.FromDateTime(start.DateTime) != today) return total;
        return new DayTotal(total.Answers + 1, total.Quiet + (now - open.Start));
    }

    /// <summary>
    /// Days in a row with at least one answer, up to today. A day without one yet does not
    /// break the run until it is over: at nine in the morning, yesterday's run still counts.
    /// Today's answers are given, since the one still holding the music is not in the file.
    /// </summary>
    public int Streak(DateOnly today, int answersToday)
    {
        var day = answersToday > 0 ? today : today.AddDays(-1);
        var run = 0;
        while (day == today ? answersToday > 0 : On(day).Answers > 0)
        {
            run++;
            day = day.AddDays(-1);
        }
        return run;
    }

    // Written to a file beside it and moved over it, so a crash halfway leaves the old file
    // whole. A failure costs today's numbers after a restart, never the music.
    private void Save()
    {
        if (_path is null) return;
        try
        {
            var days = new JsonObject();
            foreach (var (day, total) in _days)
                days[day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)] = new JsonObject
                {
                    ["answers"] = total.Answers,
                    ["quietSeconds"] = Math.Round(total.Quiet.TotalSeconds),
                };
            var json = new JsonObject { ["days"] = days }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
