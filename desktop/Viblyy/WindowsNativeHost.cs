using System.IO.Pipes;
using System.Text;
using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// The Windows half of <see cref="NativeHost"/>: the relay reaches the app over its named
/// pipes, and Chrome finds the relay through a registry key.
/// </summary>
public static class WindowsNativeHost
{
    /// <summary>Chrome's key. Edge and Brave read Chrome's too.</summary>
    public const string ChromeKey = @"Software\Google\Chrome\NativeMessagingHosts\" + NativeHost.Name;

    /// <summary>The relay, on Chrome's stdin and stdout.</summary>
    public static int Serve(string pipeName)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return Serve(pipeName, input, output);
    }

    /// <summary>The same, on any pair of streams: Chrome's, or a test's.</summary>
    public static int Serve(string pipeName, Stream input, Stream output, int listenRetryMs = NativeHost.ListenRetryMs) =>
        NativeHost.Serve(new PipeTarget(pipeName), input, output, listenRetryMs);

    /// <summary>The app behind its inbox pipe, its outbox pipe and its open request.</summary>
    private sealed class PipeTarget(string pipeName) : IRelayTarget
    {
        public bool IsRunning() => SignalClient.Exists(pipeName);

        public bool Open() => OpenRequest.Send(pipeName, OpenRequest.Page.Now);

        public bool Send(Signal signal) => SignalClient.TrySend(pipeName, signal);

        public TextReader? ConnectOutbox()
        {
            var outPipe = Outbox.NameFor(pipeName);
            if (!SignalClient.Exists(outPipe)) return null;
            var pipe = new NamedPipeClientStream(".", outPipe, PipeDirection.In, PipeOptions.CurrentUserOnly);
            try
            {
                pipe.Connect(SignalClient.ConnectTimeoutMs);
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
            return new StreamReader(pipe, new UTF8Encoding(false));
        }
    }

    /// <summary>
    /// Tells Chrome where the host is: a manifest next to the log, and the key that points at
    /// it. Written at every start, so a moved exe is found again.
    ///
    /// Packaged, three things change. The manifest goes in the package's LocalState, a real
    /// folder Chrome can read (%LOCALAPPDATA%\Viblyy would be redirected into the package).
    /// Chrome is told to start the execution alias, since the package's own folder is named
    /// after the version and moves at every update. And the key is real only because the
    /// package turns registry virtualization off (AppxManifest.xml, Windows 10 1903 and
    /// later); otherwise the write lands in the package's private hive, where Chrome does
    /// not look.
    ///
    /// The Store's package names the store's extension only. The development package and a
    /// loose exe name the unpacked one too, which is what they are tried with
    /// (<see cref="Packaged.IsStore"/>).
    ///
    /// Not packaged but started from inside another app's package, the same happens to
    /// that app's hive. <see cref="Container"/> gets out before this runs.
    /// </summary>
    public static void Register(string exePath, Action<string> log, string keyPath = ChromeKey, string? folder = null)
    {
        try
        {
            folder ??= Packaged.DataFolder;
            Directory.CreateDirectory(folder);
            var manifest = ManifestIn(folder);
            var text = NativeHost.HostManifest(Packaged.IsPackaged ? Packaged.AliasPath : exePath, unpacked: !Packaged.IsStore);
            if (!File.Exists(manifest) || File.ReadAllText(manifest) != text) File.WriteAllText(manifest, text);
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (key.GetValue("") as string != manifest) key.SetValue("", manifest, RegistryValueKind.String);
            log($"[viblyy/browser] registered with Chrome: {manifest}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log($"[viblyy/browser] could not register with Chrome: {e.Message}");
        }
    }

    /// <summary>The host's manifest, beside the log.</summary>
    public static string ManifestIn(string folder) => Path.Combine(folder, NativeHost.Name + ".json");

    /// <summary>
    /// Takes the key and the manifest out again: the part of "Before you uninstall" that an
    /// uninstall cannot do, since a package runs no code on its way out and the key is outside
    /// it. The key goes only while it still names this app's manifest, so a loose viblyy.exe
    /// that registered itself since is left linked. The next start registers again.
    /// </summary>
    public static bool Unregister(Action<string> log, string keyPath = ChromeKey, string? folder = null)
    {
        try
        {
            var manifest = ManifestIn(folder ?? Packaged.DataFolder);
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                if (key?.GetValue("") is string named && !string.Equals(named, manifest, StringComparison.OrdinalIgnoreCase))
                {
                    log($"[viblyy/browser] Chrome's key names another manifest, left alone: {named}");
                    return true;
                }
            }
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            File.Delete(manifest);
            log("[viblyy/browser] unregistered from Chrome");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log($"[viblyy/browser] could not unregister from Chrome: {e.Message}");
            return false;
        }
    }
}
