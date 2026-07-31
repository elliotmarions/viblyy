using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Flow.Probe;

/// <summary>Det appen och sensorn måste vara överens om för att prata: token och port.</summary>
public sealed record LinkRecord(string Token, int Port);

/// <summary>
/// Token genereras en gång, vid första start, och ligger kvar. Sensorn kan inte läsa
/// filer — användaren kopierar värdet ur <c>flow-probe pair</c> och klistrar in det i
/// tilläggets inställningar. Att den ändå ligger på disk är för att den ska överleva
/// omstart: en token som roterar vid varje start hade tvingat fram ny parkoppling
/// varje gång appen startar om.
/// </summary>
public static class LinkStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Flow", "link.json");

    public static LinkRecord? Read()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            return JsonSerializer.Deserialize<LinkRecord>(File.ReadAllText(Path), Json);
        }
        catch (Exception ex)
        {
            // Regel 4: en trasig fil är ett giltigt tillstånd. Vi skriver en ny.
            Log($"kunde inte läsa {Path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Läser befintlig token, eller skapar en ny om det är första gången.</summary>
    public static string EnsureToken()
    {
        var existing = Read();
        if (existing is not null && !string.IsNullOrWhiteSpace(existing.Token)) return existing.Token;

        // 32 byte ur en kryptografisk källa. Base64url så att den går att markera
        // med dubbelklick och klistra in utan att tecken förvanskas på vägen.
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

        Write(new LinkRecord(token, existing?.Port ?? 0));
        return token;
    }

    /// <summary>
    /// Skriver ned vilken port servern faktiskt band. Sensorn provar hela intervallet
    /// ändå, men en tray-app och en människa som felsöker ska slippa gissa.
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
    /// LocalApplicationData ligger redan i användarens profil, men de ärvda reglerna
    /// därifrån ger även Administrators och SYSTEM läsrätt. Token är det enda som
    /// skiljer sensorn från vilket annat program som helst på maskinen, så arvet bryts
    /// och bara den inloggade användaren blir kvar.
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
            // Misslyckas det ligger filen kvar med profilens arv — sämre, men inte
            // öppet för andra användare. Att krascha här vore värre.
            Log($"kunde inte begränsa åtkomsten till {path}: {ex.Message}");
        }
    }

    private static void Log(string message) => Console.Error.WriteLine($"[flow/link] {message}");
}
