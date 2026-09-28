namespace Viblyy.Tests;

/// <summary>The Windows box for the account's tokens (Program sets it). The account's own tests are in Viblyy.Core.Tests.</summary>
public class DpapiSecretBoxTests
{
    private static readonly byte[] Entropy = "viblyy-test"u8.ToArray();

    [Fact]
    public void What_is_sealed_opens_again_and_is_not_kept_in_the_clear()
    {
        var box = new DpapiSecretBox();
        var plain = "refresh-token"u8.ToArray();
        var sealedBytes = box.Protect(plain, Entropy);

        Assert.False(sealedBytes.AsSpan().IndexOf(plain) >= 0);
        Assert.Equal(plain, box.Unprotect(sealedBytes, Entropy));
    }

    [Fact]
    public void Other_entropy_does_not_open_it()
    {
        var box = new DpapiSecretBox();
        var sealedBytes = box.Protect("refresh-token"u8.ToArray(), Entropy);

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => box.Unprotect(sealedBytes, "other"u8.ToArray()));
    }
}
