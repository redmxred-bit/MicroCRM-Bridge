using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;

namespace MicroCRM.Bridge;

internal sealed record LocalOrganizationProfile(
    int SchemaVersion, string Product, string OrganizationName, string ClientId,
    string ClientSecret, string RedirectUri, string DefaultMatchMode, DateTimeOffset CreatedUtc);

internal sealed record EncryptedOrganizationProfile(
    string Format, int Version, string Kdf, int Iterations, string Salt, string Nonce, string Tag, string Ciphertext);

internal static class OrganizationProfileCrypto
{
    private const int Iterations = 600_000;

    public static EncryptedOrganizationProfile Encrypt(LocalOrganizationProfile profile, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(profile);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
            return new EncryptedOrganizationProfile(
                "MicroCRM-Encrypted-Profile", 1, "PBKDF2-SHA256", Iterations,
                Convert.ToBase64String(salt), Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag), Convert.ToBase64String(ciphertext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static void RunSelfTests()
    {
        var original = new LocalOrganizationProfile(
            1, "MicroCRM Bridge", "Test Organization", "client-id-test",
            "secret-that-must-not-leak", "https://example.org/oauth/callback",
            "List", DateTimeOffset.UtcNow);
        var encrypted = Encrypt(original, "a-strong-test-passphrase");
        if (encrypted.Ciphertext.Contains(original.ClientSecret, StringComparison.Ordinal))
            throw new InvalidOperationException("Profile self-test failed: plaintext secret leaked into ciphertext.");
        var decrypted = Decrypt(encrypted, "a-strong-test-passphrase");
        if (decrypted != original)
            throw new InvalidOperationException("Profile self-test failed: encrypted profile round-trip differs.");

        var rejectedWrongPassword = false;
        try { _ = Decrypt(encrypted, "incorrect-passphrase"); }
        catch (InvalidOperationException) { rejectedWrongPassword = true; }
        if (!rejectedWrongPassword)
            throw new InvalidOperationException("Profile self-test failed: incorrect password was accepted.");

        var bytes = Convert.FromBase64String(encrypted.Ciphertext);
        bytes[0] ^= 0x01;
        var tampered = encrypted with { Ciphertext = Convert.ToBase64String(bytes) };
        var rejectedTampering = false;
        try { _ = Decrypt(tampered, "a-strong-test-passphrase"); }
        catch (InvalidOperationException) { rejectedTampering = true; }
        if (!rejectedTampering)
            throw new InvalidOperationException("Profile self-test failed: modified ciphertext was accepted.");
    }

    public static LocalOrganizationProfile Decrypt(EncryptedOrganizationProfile profile, string password)
    {
        if (profile.Format != "MicroCRM-Encrypted-Profile" || profile.Version != 1 ||
            profile.Kdf != "PBKDF2-SHA256" || profile.Iterations != Iterations)
            throw new InvalidOperationException("Неподдерживаемый формат зашифрованного профиля.");
        byte[] salt, nonce, tag, ciphertext;
        try
        {
            salt = Convert.FromBase64String(profile.Salt);
            nonce = Convert.FromBase64String(profile.Nonce);
            tag = Convert.FromBase64String(profile.Tag);
            ciphertext = Convert.FromBase64String(profile.Ciphertext);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Файл профиля повреждён или имеет неверный формат.");
        }
        if (salt.Length != 16 || nonce.Length != 12 || tag.Length != 16 || ciphertext.Length == 0 || ciphertext.Length > 48 * 1024)
            throw new InvalidOperationException("Размеры криптографических данных профиля недопустимы.");

        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, profile.Iterations, HashAlgorithmName.SHA256, 32);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return JsonSerializer.Deserialize<LocalOrganizationProfile>(plaintext)
                ?? throw new InvalidOperationException("Не удалось прочитать содержимое профиля.");
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Неверный пароль или файл профиля повреждён.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

internal sealed class PasswordPromptForm : Form
{
    private readonly TextBox _password = new() { Width = 340, UseSystemPasswordChar = true };
    private PasswordPromptForm(string title, string prompt)
    {
        Text = title; Width = 410; Height = 155; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        var label = new Label { Text = prompt, Dock = DockStyle.Top, Height = 42, Padding = new Padding(8) };
        _password.Left = 18; _password.Top = 48;
        var ok = new Button { Text = "Продолжить", DialogResult = DialogResult.OK, Left = 190, Top = 82, Width = 90 };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Left = 286, Top = 82, Width = 90 };
        Controls.Add(label); Controls.Add(_password); Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }

    public static string? ShowPrompt(IWin32Window owner, string title, string prompt)
    {
        using var form = new PasswordPromptForm(title, prompt);
        return form.ShowDialog(owner) == DialogResult.OK ? form._password.Text : null;
    }
}
