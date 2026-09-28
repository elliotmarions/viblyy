namespace Viblyy.Mac;

/// <summary>
/// "Open at login", as a LaunchAgent in <c>~/Library/LaunchAgents</c>: the one way that works
/// on every macOS the app runs on and for an app that is not signed. SMAppService is the modern
/// one, from macOS 13 and for a signed app; it replaces this once the app is signed.
/// The agent starts the app with <c>tray --autostart</c>, which opens nothing, the way the
/// Windows app's Run key does.
/// </summary>
public static class LoginItem
{
    public const string Label = "com.viblyy.desktop";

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

    public static string Plist(string exePath) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key>
          <string>{Label}</string>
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
