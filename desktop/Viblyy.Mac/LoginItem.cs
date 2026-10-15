namespace Viblyy.Mac;

/// <summary>
/// "Open at login", as a LaunchAgent in <c>~/Library/LaunchAgents</c>: the one way that works
/// on every macOS the app runs on and for an app that is not signed. SMAppService is the modern
/// one, from macOS 13 and for a signed app; it replaces this once the app is signed.
/// <c>AssociatedBundleIdentifiers</c> names the app the agent belongs to. Without it, Login Items
/// in System Settings and the "Background Items Added" notice show the name in the signing
/// certificate, which for this app is a person's, not "Viblyy" (told of a friend's Mac,
/// 2026-10-11, and what Apple's "Updating helper executables from earlier versions of macOS" says).
/// macOS takes the key only when the program and the app are signed by the same team, which
/// they are, being one file.
/// The agent starts the app with <c>tray --autostart</c>, which opens nothing, the way the
/// Windows app's Run key does.
/// </summary>
public static class LoginItem
{
    public const string Label = "com.viblyy.desktop";

    /// <summary>CFBundleIdentifier in Info.plist; a test holds the two together.</summary>
    public const string BundleId = "com.viblyy.desktop";

    public static string PlistPath => Path.Combine(
        Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "LaunchAgents", $"{Label}.plist");

    public static bool IsOn() => File.Exists(PlistPath);

    public static void Set(bool on, string exePath)
    {
        if (!on)
        {
            try { File.Delete(PlistPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
        File.WriteAllText(PlistPath, Plist(exePath));
    }

    /// <summary>Whether the agent on disk is not the one this build would write for this path.</summary>
    public static bool IsStale(string onDisk, string exePath) => onDisk != Plist(exePath);

    /// <summary>
    /// Writes the agent again when it is on and an earlier build wrote it. Returns whether it did.
    /// Never turns it on: off stays off.
    /// </summary>
    public static bool Refresh(string exePath)
    {
        if (!IsOn() || !IsStale(File.ReadAllText(PlistPath), exePath)) return false;
        File.WriteAllText(PlistPath, Plist(exePath));
        return true;
    }

    public static string Plist(string exePath) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key>
          <string>{Label}</string>
          <key>AssociatedBundleIdentifiers</key>
          <array>
            <string>{BundleId}</string>
          </array>
          <key>ProgramArguments</key>
          <array>
            <string>{System.Security.SecurityElement.Escape(exePath)}</string>
            <string>tray</string>
            <string>--autostart</string>
          </array>
          <key>RunAtLoad</key>
          <true/>
          <key>ProcessType</key>
          <string>Interactive</string>
        </dict>
        </plist>
        """;
}
