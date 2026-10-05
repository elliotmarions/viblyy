using Microsoft.Win32;

namespace Viblyy.Tests;

/// <summary>
/// What a Store uninstall leaves behind (2026-10-01). The packaged app keeps its choices in
/// its own folder, and the one key outside it, Chrome's, can be taken out before an uninstall.
/// Every test works under its own key and folder, never the real ones.
/// </summary>
public class UninstallTests
{
    private static string TestKey() => $@"Software\Viblyy.Tests\{Guid.NewGuid():N}";

    private static string TestFolder() => Path.Combine(Path.GetTempPath(), "viblyy-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void The_first_packaged_start_copies_the_choices_an_earlier_build_left_in_the_registry()
    {
        var keyPath = TestKey();
        var folder = TestFolder();
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue("DuckLevel", 15, RegistryValueKind.DWord);
                key.SetValue("Theme", "light", RegistryValueKind.String);
                key.SetValue("WslHooks", new[] { "Ubuntu" }, RegistryValueKind.MultiString);
                key.SetValue("Odd", 5L, RegistryValueKind.QWord);
            }
            var store = new JsonSettingsStore(Path.Combine(folder, PackagedSettings.FileName));

            PackagedSettings.Import(store, keyPath);

            Assert.Equal(15, store.Get("DuckLevel"));
            Assert.Equal("light", store.Get("Theme"));
            Assert.Equal(new[] { "Ubuntu" }, (string[])store.Get("WslHooks")!);
            Assert.Null(store.Get("Odd"));
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.NotNull(key);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Nothing_to_copy_writes_nothing()
    {
        var folder = TestFolder();
        var store = new JsonSettingsStore(Path.Combine(folder, PackagedSettings.FileName));

        PackagedSettings.Import(store, TestKey());

        Assert.Empty(store.Names());
        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void Chromes_key_and_the_manifest_come_out_again()
    {
        var keyPath = TestKey();
        var folder = TestFolder();
        try
        {
            WindowsNativeHost.Register(@"C:\Viblyy\viblyy.exe", _ => { }, keyPath, folder);
            var manifest = WindowsNativeHost.ManifestIn(folder);
            Assert.True(File.Exists(manifest));
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal(manifest, key!.GetValue(""));

            Assert.True(WindowsNativeHost.Unregister(_ => { }, keyPath, folder));

            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Null(key);
            Assert.False(File.Exists(manifest));
            Assert.True(WindowsNativeHost.Unregister(_ => { }, keyPath, folder));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_key_that_names_another_manifest_is_left_alone()
    {
        var keyPath = TestKey();
        var folder = TestFolder();
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
                key.SetValue("", @"C:\Elsewhere\com.viblyy.desktop.json");

            Assert.True(WindowsNativeHost.Unregister(_ => { }, keyPath, folder));

            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal(@"C:\Elsewhere\com.viblyy.desktop.json", key!.GetValue(""));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        }
    }
}
