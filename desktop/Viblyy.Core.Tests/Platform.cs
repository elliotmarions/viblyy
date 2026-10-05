using System.Runtime.CompilerServices;

namespace Viblyy.Tests;

/// <summary>
/// A box for the account's tokens that works on every system the tests run on. It seals
/// nothing — the point here is AccountStore's files and its handling of a box that fails,
/// not the platform's cryptography, which the apps get from DPAPI and the Keychain.
/// Choices stay in memory (SettingsStore's default): a test must never write a person's
/// settings.
/// </summary>
internal static class Platform
{
    [ModuleInitializer]
    internal static void UseTestSecrets() => AppPlatform.Secrets = new ReversingBox();

    private sealed class ReversingBox : ISecretBox
    {
        public byte[] Protect(byte[] plain, byte[] entropy) => [.. entropy, .. plain.Reverse()];

        public byte[] Unprotect(byte[] sealedBytes, byte[] entropy) =>
            sealedBytes.Take(entropy.Length).SequenceEqual(entropy)
                ? [.. sealedBytes.Skip(entropy.Length).Reverse()]
                : throw new System.Security.Cryptography.CryptographicException("sealed with other entropy");
    }
}
