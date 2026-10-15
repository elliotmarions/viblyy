namespace Viblyy.Mac.Tests;

/// <summary>
/// The account's key on its way into the Keychain. The line is checked as text anywhere; that
/// the Keychain takes it that way is checked only on a Mac, which is the manual run of
/// desktop-macos.yml, with a key of the test's own that is removed again.
/// </summary>
public class KeychainTests
{
    private const string TestService = "Viblyy account key (test)";

    [Fact]
    public void The_key_is_one_line_for_security_to_read_with_the_service_in_quotes()
    {
        var key = Enumerable.Range(0, 64).Select(i => (byte)(i * 4 + 3)).ToArray();

        var line = KeychainSecretBox.AddLine("Viblyy account key", key);

        Assert.Equal($"add-generic-password -U -a viblyy -s \"Viblyy account key\" -w {Convert.ToBase64String(key)}\n", line);
        Assert.Equal(line.Length - 1, line.IndexOf('\n'));   // a second line would be a second command
    }

    [Fact]
    public void On_a_Mac_what_was_sealed_opens_with_the_key_the_Keychain_kept()
    {
        if (!OperatingSystem.IsMacOS()) return;

        byte[] plain = "a refresh token"u8.ToArray(), entropy = "Viblyy test"u8.ToArray();
        Forget();
        try
        {
            // The first makes the key and keeps it; the second finds it, as the next start does.
            var closed = new KeychainSecretBox(TestService).Protect(plain, entropy);

            Assert.Equal(plain, new KeychainSecretBox(TestService).Unprotect(closed, entropy));
        }
        finally
        {
            Forget();
        }
    }

    private static void Forget()
    {
        var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/security")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "delete-generic-password", "-a", "viblyy", "-s", TestService }) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit(5000);
    }
}
