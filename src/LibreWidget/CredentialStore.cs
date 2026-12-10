using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace LibreWidget;

public sealed record Credentials(string Email, string Password);

/// <summary>Keeps the LibreLinkUp sign-in on disk, encrypted for the current Windows user (DPAPI).</summary>
public sealed class CredentialStore(string? path = null)
{
    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LibreWidget", "credentials.bin");

    private readonly string _path = path ?? DefaultPath;

    public void Save(Credentials credentials)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(credentials);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllBytes(_path, ProtectedData.Protect(plain, optionalEntropy: null, DataProtectionScope.CurrentUser));
    }

    /// <summary>The saved sign-in, or null when there is none or it cannot be read.</summary>
    public Credentials? Load()
    {
        try
        {
            byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(_path), optionalEntropy: null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Credentials>(plain);
        }
        catch (Exception e) when (e is IOException or CryptographicException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}
