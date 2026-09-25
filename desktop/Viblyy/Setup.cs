using Microsoft.Win32;

namespace Viblyy;

/// <summary>The steps of the first start, in order. Not every step is shown to everyone; see <see cref="Setup.Next"/>.</summary>
public enum SetupStep { Welcome, Where, When, What, Connect, Try }

/// <summary>Where a person uses Claude, as they answered the first question of the setup.</summary>
public sealed record SetupUses(bool Code, bool Desktop, bool Browser)
{
    public static readonly SetupUses None = new(false, false, false);

    /// <summary>Until someone says otherwise, everything: nothing is hidden from a person who skipped the question.</summary>
    public static readonly SetupUses Everything = new(true, true, true);

    public bool Any => Code || Desktop || Browser;

    /// <summary>Kept in the registry as the words it is made of, so the value reads without this code.</summary>
    public string Word() => string.Join(",", new[] { Code ? "code" : null, Desktop ? "desktop" : null, Browser ? "browser" : null }.OfType<string>());

    public static SetupUses Parse(string? word)
    {
        if (word is null) return Everything;
        var parts = word.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return new SetupUses(parts.Contains("code"), parts.Contains("desktop"), parts.Contains("browser"));
    }
}

/// <summary>
/// The first start: a few questions in the window that end with the music really going down,
/// in the person's own player and their own Claude, rather than with a tour of Settings.
/// Wispr Flow's lesson: people who only tried it inside the app never met it where they work.
///
/// The order and which steps are shown are decided here, so they are tested without a
/// desktop. What was answered is kept in <c>HKCU\Software\Viblyy</c> next to the settings.
/// </summary>
public static class Setup
{
    private const string DoneValue = "SetupDone";
    private const string UsesValue = "Uses";
    private const string AutostartOfferedValue = "AutostartOffered";
    private const string HiddenOnceValue = "HiddenOnce";

    /// <summary>The welcome card's flag from before the setup: someone who closed it has met Viblyy.</summary>
    private const string WelcomeClosedValue = "WelcomeClosed";

    /// <summary>
    /// <c>VIBLYY_SETUP=show</c> opens the setup on a machine that has done it, and keeps its
    /// own flags out of the registry — for the Store screenshots and for trying a change,
    /// like <c>VIBLYY_THEME</c>. The choices made in it are real settings and are saved.
    /// </summary>
    public static bool Preview =>
        string.Equals(Environment.GetEnvironmentVariable("VIBLYY_SETUP"), "show", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The steps a person with these answers walks through. "When" is for Claude Code and the
    /// linked tabs in Chrome; Claude Desktop's chat is only known once the answer is done, so
    /// with the chat alone there is nothing to choose.
    /// </summary>
    public static IReadOnlyList<SetupStep> Steps(SetupUses uses) =>
        Enum.GetValues<SetupStep>().Where(s => s != SetupStep.When || uses.Code || uses.Browser).ToList();

    public static SetupStep Next(SetupStep step, SetupUses uses)
    {
        var steps = Steps(uses);
        var i = IndexIn(steps, step);
        return i + 1 < steps.Count ? steps[i + 1] : step;
    }

    public static SetupStep Previous(SetupStep step, SetupUses uses)
    {
        var steps = Steps(uses);
        var i = IndexIn(steps, step);
        return i > 0 ? steps[i - 1] : step;
    }

    /// <summary>"Step 2 of 5", counted without the welcome, which is not a question.</summary>
    public static (int Number, int Of) Position(SetupStep step, SetupUses uses)
    {
        var steps = Steps(uses).Where(s => s != SetupStep.Welcome).ToList();
        return (Math.Max(1, IndexIn(steps, step) + 1), steps.Count);
    }

    /// <summary>A step no longer in the list — "When", after Claude Code was unticked — counts as the one before it.</summary>
    private static int IndexIn(IReadOnlyList<SetupStep> steps, SetupStep step)
    {
        var i = steps.ToList().IndexOf(step);
        if (i >= 0) return i;
        return steps.Count(s => s < step) - 1;
    }

    /// <summary>
    /// Whether the music went down since the last step began: the proof the setup ends with.
    /// A dip that began before is an earlier answer, not this one.
    /// </summary>
    public static bool Tried(IReadOnlyList<Dip> dips, DateTimeOffset since) => dips.Any(d => d.Start >= since);

    /// <summary>
    /// Done, skipped, or met before the setup existed: the welcome card closed, Claude Code's
    /// hooks already in, or a setting already chosen. Such a person is not sent through the
    /// questions again, and is not given Start with Windows either (<see cref="TakeAutostartOffer"/>).
    /// </summary>
    public static bool IsDone(bool hooksInstalled) =>
        !Preview && (hooksInstalled || ReadFlag(DoneValue) || ReadFlag(WelcomeClosedValue) || AnySettingChosen());

    private static bool AnySettingChosen()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Prefs.Key);
            return key?.GetValueNames().Any(n => n is "DuckAt" or "DuckLevel" or "Mode") == true;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Null when skipped at the welcome: nothing was answered, so nothing is kept and everything counts as used.</summary>
    public static void MarkDone(SetupUses? uses)
    {
        WriteFlag(DoneValue);
        if (uses is null || Preview) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Prefs.Key);
            key.SetValue(UsesValue, uses.Word(), RegistryValueKind.String);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }

    /// <summary>What the person said they use. Everything, until they said.</summary>
    public static SetupUses ReadUses()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Prefs.Key);
            return SetupUses.Parse(key?.GetValue(UsesValue) as string);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return SetupUses.Everything;
        }
    }

    /// <summary>
    /// Start with Windows is turned on once, at the very first start, as Wispr Flow does: an
    /// app in the notification area that is gone after a restart looks broken. Once only, so a
    /// person who turns it off is never overruled, and never for someone who met Viblyy before
    /// the setup existed: an update must not turn on what they may have turned off. Never from
    /// a build folder either, where a developer's start would point Windows at a <c>bin</c> exe.
    /// </summary>
    public static bool TakeAutostartOffer(bool hooksInstalled, string exePath)
    {
        if (Preview || ReadFlag(AutostartOfferedValue)) return false;
        if (IsDone(hooksInstalled) || IsBuildOutput(exePath)) return false;
        WriteFlag(AutostartOfferedValue);
        return true;
    }

    /// <summary>
    /// The first time the window is closed, the app says it is still running: to someone who
    /// has not met a notification-area app, a closed window is a quit app. Once only.
    /// </summary>
    public static bool TakeFirstHide()
    {
        if (ReadFlag(HiddenOnceValue)) return false;
        WriteFlag(HiddenOnceValue);
        return true;
    }

    /// <summary>An exe in a project's build output, <c>...\bin\Debug\...</c>, rather than one a person installed.</summary>
    public static bool IsBuildOutput(string exePath) =>
        exePath.Replace('/', '\\').Contains(@"\bin\", StringComparison.OrdinalIgnoreCase);

    private static bool ReadFlag(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Prefs.Key);
            return key?.GetValue(name) is int on && on == 1;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static void WriteFlag(string name)
    {
        if (Preview) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Prefs.Key);
            key.SetValue(name, 1, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }
}
