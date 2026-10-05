using System.Security.Cryptography;

namespace Viblyy;

/// <summary>The Windows box for the account's tokens: DPAPI, for the current user.</summary>
public sealed class DpapiSecretBox : ISecretBox
{
    public byte[] Protect(byte[] plain, byte[] entropy) =>
        ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] sealedBytes, byte[] entropy) =>
        ProtectedData.Unprotect(sealedBytes, entropy, DataProtectionScope.CurrentUser);
}
