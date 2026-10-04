namespace Viblyy.Mac.Tests;

/// <summary>
/// Where the app runs from, by its path alone. The two paths that do not stay are the ones
/// a Mac gave on 2026-10-04: the image's own window, and App Translocation.
/// </summary>
public sealed class RunsFromTests
{
    [Theory]
    [InlineData("/Applications/Viblyy.app/Contents/MacOS/viblyy")]
    [InlineData("/Users/someone/Applications/Viblyy.app/Contents/MacOS/viblyy")]
    [InlineData("/Users/runner/work/viblyy/viblyy/dist/macos/arm64/Viblyy.app/Contents/MacOS/viblyy")]
    [InlineData(null)]
    public void A_place_on_the_disk_stays(string? executable) =>
        Assert.Equal(Place.Stays, RunsFrom.Of(executable));

    [Fact]
    public void Opened_in_the_images_window_is_the_disk_image() =>
        Assert.Equal(Place.DiskImage, RunsFrom.Of("/Volumes/Viblyy/Viblyy.app/Contents/MacOS/viblyy"));

    [Fact]
    public void A_quarantined_copy_Finder_did_not_move_is_translocated() =>
        Assert.Equal(Place.Translocated, RunsFrom.Of(
            "/private/var/folders/jc/1p6k_w3j5h93q8kqfw02kh4r0000gn/T/AppTranslocation/6400CD15-927F-4FC4-90E2-C52A975665B4/d/Viblyy.app/Contents/MacOS/viblyy"));

    [Fact]
    public void Only_a_place_that_goes_away_has_something_to_say()
    {
        Assert.Null(RunsFrom.Body(Place.Stays));
        Assert.Null(RunsFrom.Line(Place.Stays));
        foreach (var place in new[] { Place.DiskImage, Place.Translocated })
        {
            Assert.Contains("Applications", RunsFrom.Body(place));
            Assert.Contains("Applications", RunsFrom.Line(place));
        }
    }
}
