namespace Viblyy.Tests;

/// <summary>
/// The macOS store for a person's choices, and what the readers make of it. The kinds are the
/// registry's — string, int, string[] — so a reader written against the registry reads the file
/// the same way.
/// </summary>
// Both swap SettingsStore.Current, which is one for the whole process: not side by side.
[Collection("SettingsStore.Current")]
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "viblyy-settings-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_folder, "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void Every_kind_comes_back_as_it_was_written_even_through_a_new_store()
    {
        new JsonSettingsStore(File_).Set("Mode", "pause");
        new JsonSettingsStore(File_).Set("DuckLevel", 22);
        new JsonSettingsStore(File_).Set("WslHooks", new[] { "Ubuntu", "Debian" });

        var store = new JsonSettingsStore(File_);
        Assert.Equal("pause", store.Get("Mode"));
        Assert.Equal(22, store.Get("DuckLevel"));
        Assert.Equal(new[] { "Ubuntu", "Debian" }, store.Get("WslHooks"));
        Assert.Equal(["DuckLevel", "Mode", "WslHooks"], store.Names().Order());
    }

    [Fact]
    public void Nothing_written_yet_is_nothing_and_no_file_is_made_by_reading()
    {
        var store = new JsonSettingsStore(File_);

        Assert.Null(store.Get("Mode"));
        Assert.Empty(store.Names());
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void A_broken_file_reads_as_empty_and_the_next_write_repairs_it()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File_, "{ not json");
        var store = new JsonSettingsStore(File_);

        Assert.Null(store.Get("Mode"));
        store.Set("Mode", "duck");
        Assert.Equal("duck", new JsonSettingsStore(File_).Get("Mode"));
    }

    [Fact]
    public void A_value_of_a_kind_the_registry_never_held_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new JsonSettingsStore(File_).Set("Level", 0.15));
        Assert.Throws<ArgumentException>(() => new MemorySettingsStore().Set("Level", 0.15));
    }

    [Fact]
    public void Deleting_takes_the_one_value_away()
    {
        var store = new JsonSettingsStore(File_);
        store.Set("Mode", "pause");
        store.Set("Theme", "light");

        store.Delete("Mode");
        store.Delete("Missing");

        Assert.Null(store.Get("Mode"));
        Assert.Equal("light", store.Get("Theme"));
    }

    [Fact]
    public void The_readers_read_the_file_as_they_read_the_registry()
    {
        var before = SettingsStore.Current;
        try
        {
            var store = new JsonSettingsStore(File_);
            SettingsStore.Current = store;
            store.Set("DuckAt", "on-response-start");
            store.Set("Uses", "code");

            Assert.Equal(DuckAt.AsItArrives, Prefs.ReadDuckAt());
            Assert.True(Setup.IsDone(hooksInstalled: false));

            Prefs.WriteWslHooks(["Ubuntu", "ubuntu"]);
            Assert.Equal(["Ubuntu"], Prefs.ReadWslHooks());
            Prefs.WriteWslHooks([]);
            Assert.Null(store.Get("WslHooks"));
        }
        finally
        {
            SettingsStore.Current = before;
        }
    }

    [Fact]
    public void While_tasks_run_is_kept_as_a_word_and_read_back()
    {
        var before = SettingsStore.Current;
        try
        {
            var store = new JsonSettingsStore(File_);
            SettingsStore.Current = store;

            Prefs.WriteWhileTasksRun(WhileTasksRun.StayUp);
            Assert.Equal("stay-up", store.Get("WhileTasksRun"));
            Assert.Equal(WhileTasksRun.StayUp, Prefs.ReadWhileTasksRun());

            Prefs.WriteWhileTasksRun(WhileTasksRun.GoDown);
            Assert.Equal("go-down", store.Get("WhileTasksRun"));
            Assert.Equal(WhileTasksRun.GoDown, Prefs.ReadWhileTasksRun());
        }
        finally
        {
            SettingsStore.Current = before;
        }
    }
}
