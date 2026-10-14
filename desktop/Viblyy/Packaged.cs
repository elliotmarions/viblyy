using System.Runtime.InteropServices;

namespace Viblyy;

/// <summary>
/// Whether this exe runs from its MSIX package (the Microsoft Store build, D7b) or as a
/// loose exe copied by hand. Three things differ, and each asks here:
///
/// <list type="bullet">
/// <item>Start with Windows: a package declares a startup task, and the Run key would name a
/// versioned folder under WindowsApps that moves at every update (<see cref="Autostart"/>).</item>
/// <item>The hooks' command: the same versioned folder cannot be written into someone's
/// settings, so they call the package's execution alias instead (<see cref="HookCommandPath"/>).</item>
/// <item>The log: a package's writes to %LOCALAPPDATA% are redirected into the package, so it
/// is written to the package's own folder, where "Open the log" can find it (<see cref="LogFile"/>).</item>
/// </list>
/// </summary>
public static class Packaged
{
    private const int AppModelErrorNoPackage = 15700;

    public static bool IsPackaged { get; } = Detect();

    /// <summary>The name Partner Center gave the Store's package (tools/pack-msix.ps1, <c>-Store</c>).</summary>
    public const string StoreIdentity = "Viblyy.Viblyy";

    /// <summary>
    /// The package people install from the Microsoft Store, and not the development one that
    /// installs beside it (<c>Viblyy.Dev</c>). Asked when Chrome is told which extensions may
    /// start the host (<see cref="WindowsNativeHost.Register"/>).
    /// </summary>
    public static bool IsStore => IsPackaged && Windows.ApplicationModel.Package.Current.Id.Name == StoreIdentity;

    /// <summary>The name the package declares for its startup task (desktop/Package/AppxManifest.xml).</summary>
    public const string StartupTaskId = "ViblyyStartup";

    /// <summary>The execution alias the package declares. Windows puts it on the PATH, in this folder.</summary>
    public static string AliasPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "viblyy.exe");

    /// <summary>
    /// Where the app keeps its own files — the log, the duck journal, Chrome's host manifest:
    /// the package's LocalState when packaged, a real folder that writes to %LOCALAPPDATA%
    /// would be redirected into anyway, and %LOCALAPPDATA%\Viblyy when not.
    /// </summary>
    public static string DataFolder => IsPackaged
        ? Windows.Storage.ApplicationData.Current.LocalFolder.Path
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Viblyy");

    /// <summary>What a hook should run: the alias when packaged, this exe's own path when not.</summary>
    public static string HookCommandPath(string exePath) => IsPackaged ? AliasPath : exePath;

    private static bool Detect()
    {
        var length = 0;
        return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);
}
