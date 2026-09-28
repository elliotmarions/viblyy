namespace Viblyy.Tests;

public class LogFileTests
{
    private static string Folder() => Path.Combine(Path.GetTempPath(), "viblyy-log-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Lines_are_appended_with_the_time()
    {
        var folder = Folder();
        var log = new LogFile(folder);
        log.Write("one");
        log.Write("two");

        var lines = File.ReadAllLines(log.FilePath);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("  one", lines[0]);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}  two$", lines[1]);
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_full_file_becomes_the_old_one_and_a_new_one_starts()
    {
        var folder = Folder();
        var log = new LogFile(folder);
        var line = new string('x', 1000);
        for (var i = 0; i < LogFile.Limit / 1000 + 5; i++) log.Write(line);

        var old = Path.Combine(folder, "viblyy.old.log");
        Assert.True(File.Exists(old));
        Assert.True(new FileInfo(old).Length <= LogFile.Limit);
        Assert.True(new FileInfo(log.FilePath).Length < LogFile.Limit);
        Directory.Delete(folder, recursive: true);
    }
}
