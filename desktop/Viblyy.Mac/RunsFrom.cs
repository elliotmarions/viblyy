namespace Viblyy.Mac;

/// <summary>Whether the place the app runs from is one it will still be in tomorrow.</summary>
public enum Place
{
    /// <summary>Applications, or anywhere else on a disk that stays.</summary>
    Stays,

    /// <summary>Opened in the disk image's own window, without being dragged out of it.</summary>
    DiskImage,

    /// <summary>Run by macOS from a temporary, read-only copy (App Translocation).</summary>
    Translocated,
}

/// <summary>
/// Where the app runs from. Three things hold the app's own path: the manifest each browser
/// finds the relay by (<see cref="MacNativeHost"/>), Claude Code's hooks, and the login item.
/// From a place that goes away each of them points nowhere afterwards, and fails without a
/// word.
///
/// Measured on a Mac, 2026-10-04 (macOS 26.6): opened in the image's window, the app ran
/// from <c>/Volumes/Viblyy/Viblyy.app</c> and wrote that into Chrome's manifest; a
/// quarantined copy that Finder had not moved ran from
/// <c>/private/var/folders/…/AppTranslocation/&lt;id&gt;/d/Viblyy.app</c> and wrote that.
/// So from either, none of the three is written, and Settings says to move the app.
/// </summary>
public static class RunsFrom
{
    public const string Title = "Move Viblyy to Applications";

    public static Place Here { get; } = Of(Environment.ProcessPath);

    public static Place Of(string? executable)
    {
        if (executable is null) return Place.Stays;
        if (executable.Contains("/AppTranslocation/", StringComparison.Ordinal)) return Place.Translocated;
        // An image mounts under /Volumes, and so does a disk that can be unplugged: the path
        // goes away with either.
        if (executable.StartsWith("/Volumes/", StringComparison.Ordinal)) return Place.DiskImage;
        return Place.Stays;
    }

    /// <summary>What Settings says instead of the settings, and null where the app stays.</summary>
    public static string? Body(Place place) => place switch
    {
        Place.DiskImage =>
            "Viblyy is running from its disk image, and that goes away when the image is ejected. "
            + "Quit Viblyy, drag it onto Applications in the image's window, and open it from there.",
        Place.Translocated =>
            "macOS is running this copy of Viblyy from a temporary place, because it was opened where it was downloaded. "
            + "Quit Viblyy, move it to Applications in Finder, and open it from there.",
        _ => null,
    };

    /// <summary>The same in a line, for the log and for <c>viblyy hooks install</c>.</summary>
    public static string? Line(Place place) => place switch
    {
        Place.DiskImage => "running from a disk image: move Viblyy to Applications. Its path is written nowhere from here",
        Place.Translocated => "run by macOS from a temporary copy: move Viblyy to Applications in Finder. Its path is written nowhere from here",
        _ => null,
    };
}
