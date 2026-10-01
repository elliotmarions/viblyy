using System.Security.Cryptography;

namespace Viblyy;

/// <summary>
/// What the shared code needs from the system it runs on and cannot find out for itself:
/// where the app keeps its files, and how a secret is kept from other users of the machine.
/// Program sets both before anything is read (on Windows: the package's LocalState or
/// %LOCALAPPDATA%\Viblyy, and DPAPI; on macOS: Application Support and the Keychain).
/// </summary>
public static class AppPlatform
{
    /// <summary>The log, the duck journal, the account, the statistics.</summary>
    public static string DataFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Viblyy");

    public static ISecretBox Secrets { get; set; } = new NoSecretBox();

    /// <summary>
    /// The person's preferred languages, in order, as the system keeps them: Settings'
    /// language list on Windows, System Settings' on the Mac. Claude Desktop picks its own
    /// language from this list when none was chosen in it (<see cref="ClaudeLanguage"/>).
    /// Nothing set is no list, and the display language stands in.
    /// </summary>
    public static Func<IReadOnlyList<string>> SystemLanguages { get; set; } = () => [];
}

/// <summary>
/// Seals a secret — the account's tokens — so that only this user on this machine can open
/// it. Both directions throw <see cref="CryptographicException"/> when they cannot, which is
/// what AccountStore reads as "nothing kept".
/// </summary>
public interface ISecretBox
{
    byte[] Protect(byte[] plain, byte[] entropy);
    byte[] Unprotect(byte[] sealedBytes, byte[] entropy);
}

/// <summary>
/// No box set: a secret is never written in the clear by mistake. Reading finds nothing and
/// writing fails, loudly, which a missing line in Program would otherwise hide.
/// </summary>
public sealed class NoSecretBox : ISecretBox
{
    public byte[] Protect(byte[] plain, byte[] entropy) => throw new CryptographicException("no secret box was set for this platform");
    public byte[] Unprotect(byte[] sealedBytes, byte[] entropy) => throw new CryptographicException("no secret box was set for this platform");
}
