using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Vibly.Probe;

/// <summary>What the app and the sensor must agree on in order to talk: token and port.</summary>
public sealed record LinkRecord(string Token, int Port);

/// <summary>
/// The token is generated once, at first start, and stays. The sensor cannot read
/// files — the user copies the value out of <c>vibly-probe pair</c> and pastes it into
/// the extension's settings. That it lives on disk at all is so it survives a restart:
/// a token that rotated at every start would have forced a new pairing every time the
/// app restarts.
/// </summary>
public static class LinkStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Vibly", "link.json");

    public static LinkRecord? Read()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            return JsonSerializer.Deserialize<LinkRecord>(File.ReadAllText(Path), Json);
        }
        catch (Exception ex)
        {
            // Rule 4: a broken file is a valid state. We write a new one.
            Log($"could not read {Path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Reads the existing token, or creates a new one if this is the first time.</summary>
    public static string EnsureToken()
    {
        var existing = Read();
        if (existing is not null && !string.IsNullOrWhiteSpace(existing.Token)) return existing.Token;

        // 32 bytes from a cryptographic source. Base64url so it can be selected with a
        // double-click and pasted without characters being mangled on the way.
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        Write(new LinkRecord(token, existing?.Port ?? 0));
        return token;
    }

    /// <summary>
    /// Writes down which port the server actually bound. The sensor tries the whole range
    /// anyway, but a tray app and a human debugging should not have to guess.
    /// </summary>
    public static void RecordPort(int port)
    {
        var current = Read();
        if (current?.Port == port) return;
        Write(new LinkRecord(current?.Token ?? EnsureToken(), port));
    }

    private static void Write(LinkRecord record)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        File.WriteAllText(Path, JsonSerializer.Serialize(record, Json));
        RestrictToCurrentUser(Path);
    }

    /// <summary>
    /// LocalApplicationData already sits in the user's profile, but the rules inherited
    /// from there also give Administrators and SYSTEM read access. The token is the only
    /// thing that separates the sensor from any other program on the machine, so the
    /// inheritance is broken and only the logged-in user remains.
    /// </summary>
    private static void RestrictToCurrentUser(string path)
    {
        try
        {
            var user = WindowsIdentity.GetCurrent().User;
            if (user is null) return;

            var security = new FileSecurity();
            security.SetOwner(user);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
        catch (Exception ex)
        {
            // If that fails the file stays with the profile's inheritance — worse, but not
            // open to other users. Crashing here would be worse still.
            Log($"could not restrict access to {path}: {ex.Message}");
        }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[vibly/link] {message}");
}
