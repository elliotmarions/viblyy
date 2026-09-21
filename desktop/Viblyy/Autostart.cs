using Microsoft.Win32;
using Windows.ApplicationModel;

namespace Viblyy;

/// <summary>
/// Start with Windows.
///
/// A loose exe uses the current user's Run key. No administrator is needed and nothing is
/// installed: the value is one command line, and removing it is the whole undo. The value
/// names this exe by its path, so an exe that has been moved since is not "on" — the old
/// value would start nothing — and ticking the box again writes the new path.
///
/// The packaged app (<see cref="Packaged"/>) uses the startup task its manifest declares
/// instead. Its exe lives in a folder named after the version, which a Run key would lose at
/// the first update, and Windows lists the task under Settings → Apps → Startup, where the
/// person can also turn it off. Once they have, the app cannot turn it on again; it says where.
/// </summary>
public static class Autostart
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Viblyy";

    /// <summary><c>--autostart</c> tells the tray it was not started by a person, so it starts without a greeting.</summary>
    public static string CommandFor(string exePath) => $"\"{exePath}\" tray --autostart";

    public static bool IsOn(string exePath, string keyPath = RunKey)
    {
        if (Packaged.IsPackaged)
        {
            var state = Task().State;
            return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        }
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(ValueName) is string value
            && string.Equals(value, CommandFor(exePath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null when done; otherwise what to tell the person, because Windows did not allow it.</summary>
    public static string? Set(bool on, string exePath, string keyPath = RunKey)
    {
        if (Packaged.IsPackaged)
        {
            var task = Task();
            if (!on)
            {
                task.Disable();
                return null;
            }
            var state = task.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
            return state switch
            {
                StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => null,
                StartupTaskState.DisabledByUser =>
                    "Start with Windows was turned off in Windows. Turn Viblyy on under Settings → Apps → Startup.",
                _ => "Windows did not allow Viblyy to start with it (it may be turned off by your organisation).",
            };
        }

        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        if (on) key.SetValue(ValueName, CommandFor(exePath), RegistryValueKind.String);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
        return null;
    }

    /// <summary>
    /// Whether this start was Windows starting the packaged app's startup task. A startup task
    /// passes no arguments, so it cannot say <c>--autostart</c>; the activation says it instead.
    /// </summary>
    public static bool StartedByStartupTask()
    {
        if (!Packaged.IsPackaged) return false;
        try
        {
            return Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind
                == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch (Exception) { return false; }
    }

    private static StartupTask Task() =>
        StartupTask.GetAsync(Packaged.StartupTaskId).AsTask().GetAwaiter().GetResult();
}
