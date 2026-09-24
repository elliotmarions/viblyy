namespace Viblyy.Tests;

public class ContainerTests
{
    [Fact]
    public void A_path_in_Claudes_package_copy_names_Claude() =>
        Assert.Equal("Claude", Container.AppOf(@"\\?\C:\Users\ellio\AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Local\Viblyy\where.tmp"));

    [Fact]
    public void The_real_folder_names_no_app() =>
        Assert.Null(Container.AppOf(@"\\?\C:\Users\ellio\AppData\Local\Viblyy\where.tmp"));

    [Fact]
    public void A_packages_own_folders_outside_its_copy_name_no_app() =>
        Assert.Null(Container.AppOf(@"\\?\C:\Users\ellio\AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalState\x.json"));

    [Fact]
    public void A_publisher_prefix_is_left_out() =>
        Assert.Equal("WindowsTerminal", Container.AppOf(@"C:\Users\a\AppData\Local\Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalCache\Local\Viblyy\where.tmp"));

    [Fact]
    public void A_version_is_not_taken_for_a_name() =>
        Assert.Equal("PythonSoftwareFoundation.Python.3.12",
            Container.AppOf(@"C:\Users\a\AppData\Local\Packages\PythonSoftwareFoundation.Python.3.12_qbz5n2kfra8p0\LocalCache\Local\Viblyy\where.tmp"));

    [Fact]
    public void Case_does_not_matter() =>
        Assert.Equal("Claude", Container.AppOf(@"c:\users\ellio\appdata\local\packages\Claude_pzs8sxrjxfjjc\localcache\local\viblyy\where.tmp"));

    [Fact]
    public void A_start_a_moment_ago_counts_as_tried()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.True(Container.JustTried("1799999980", now));
    }

    [Fact]
    public void A_start_long_ago_does_not_stop_a_new_try()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.False(Container.JustTried("1799999000", now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a time")]
    [InlineData("1800000500")]   // in the future: a clock that moved, not a try
    public void Anything_else_is_no_try(string? written) =>
        Assert.False(Container.JustTried(written, DateTimeOffset.FromUnixTimeSeconds(1_800_000_000)));
}
