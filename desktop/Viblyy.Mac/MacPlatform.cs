using System.Diagnostics;
using System.Security.Cryptography;

namespace Viblyy.Mac;

/// <summary>
/// Where the macOS app keeps things, and what it gives the shared code (Viblyy.Core) before
/// anything reads a setting, a file or a token — the counterpart of the three lines at the
/// top of the Windows app's Program.
/// </summary>
public static class MacPlatform
{
    /// <summary>
    /// <c>~/Library/Application Support/Viblyy</c>: the settings, the log, the duck journal, the
    /// account and the inbox's socket. Made for this user alone (SocketInbox.PrepareFolder).
    /// Spelled out rather than taken from SpecialFolder, whose macOS answers have moved between
    /// .NET versions.
    /// </summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "Viblyy");

    public static string SocketPath => Path.Combine(Folder, "inbox.sock");

    public static void Install()
    {
        SettingsStore.Current = new JsonSettingsStore(Path.Combine(Folder, "settings.json"));
        AppPlatform.DataFolder = Folder;
        AppPlatform.Secrets = new KeychainSecretBox();
        AppPlatform.SystemLanguages = () => Languages.Value;
    }

    // Asked once: the list changes only in System Settings, and an app reads it at its start.
    private static readonly Lazy<IReadOnlyList<string>> Languages = new(() =>
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/defaults") { RedirectStandardOutput = true, UseShellExecute = false };
            psi.ArgumentList.Add("read");
            psi.ArgumentList.Add("-g");
            psi.ArgumentList.Add("AppleLanguages");
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return LanguagesIn(output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return [];
        }
    });

    /// <summary>
    /// The languages in what <c>defaults read -g AppleLanguages</c> prints, in order: a list
    /// in the old property-list form, <c>( "sv-SE", "en-SE" )</c>. It is what Electron's
    /// <c>getPreferredSystemLanguages</c> returns on the Mac, and so what Claude Desktop picks
    /// its language from (ClaudeLanguage).
    /// </summary>
    public static IReadOnlyList<string> LanguagesIn(string output) =>
        [.. output.Split('\n')
            .Select(line => line.Trim().TrimEnd(',').Trim('"'))
            .Where(tag => tag.Length >= 2 && tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))];
}

/// <summary>
/// The account's tokens on macOS. The key is a random one kept in the login Keychain, and the
/// tokens are sealed with it on disk: AES-CBC and an HMAC over the result (encrypt-then-MAC),
/// both in every macOS .NET runs on, where AES-GCM is not. The entropy AccountStore passes is
/// mixed into the MAC, as DPAPI mixes it into its own.
///
/// The Keychain is reached through <c>/usr/bin/security</c>, so the item's access list names
/// that tool, and a read by a later version of Viblyy does not ask the person again.
/// </summary>
public sealed class KeychainSecretBox : ISecretBox
{
    private const string Service = "Viblyy account key";
    private const string Account = "viblyy";

    public byte[] Protect(byte[] plain, byte[] entropy)
    {
        var key = Key(create: true);
        using var aes = Aes.Create();
        aes.Key = key[..32];
        aes.GenerateIV();
        var cipher = aes.EncryptCbc(plain, aes.IV);
        byte[] body = [.. aes.IV, .. cipher];
        return [.. Mac(key, entropy, body), .. body];
    }

    public byte[] Unprotect(byte[] sealedBytes, byte[] entropy)
    {
        if (sealedBytes.Length < 32 + 16 + 16) throw new CryptographicException("too short to be sealed");
        var key = Key(create: false);
        var tag = sealedBytes[..32];
        var body = sealedBytes[32..];
        if (!CryptographicOperations.FixedTimeEquals(tag, Mac(key, entropy, body)))
            throw new CryptographicException("sealed with another key or entropy");
        using var aes = Aes.Create();
        aes.Key = key[..32];
        return aes.DecryptCbc(body[16..], body[..16]);
    }

    private static byte[] Mac(byte[] key, byte[] entropy, byte[] body) =>
        HMACSHA256.HashData(key[32..], (byte[])[.. entropy, .. body]);

    // 64 bytes: the first half encrypts, the second authenticates.
    private static byte[] Key(bool create)
    {
        var found = Run("find-generic-password", "-a", Account, "-s", Service, "-w");
        if (found.Code == 0 && TryBase64(found.Output.Trim()) is { Length: 64 } key) return key;
        if (!create) throw new CryptographicException("no key in the Keychain");

        var fresh = RandomNumberGenerator.GetBytes(64);
        var added = Run("add-generic-password", "-U", "-a", Account, "-s", Service, "-w", Convert.ToBase64String(fresh));
        return added.Code == 0 ? fresh : throw new CryptographicException($"the Keychain refused the key: {added.Error.Trim()}");
    }

    private static byte[]? TryBase64(string text)
    {
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        var psi = new ProcessStartInfo("/usr/bin/security")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            var error = p.StandardError.ReadToEnd();
            p.WaitForExit(5000);
            return (p.HasExited ? p.ExitCode : -1, output, error);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new CryptographicException($"could not run security: {e.Message}");
        }
    }
}
