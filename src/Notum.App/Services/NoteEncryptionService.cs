using System.Security.Cryptography;
using System.Text;

namespace Notum.App.Services;

public static class NoteEncryptionService
{
    private const string Prefix = "ENCv1:";
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;

    public static (string Payload, string SaltBase64, string HashBase64) Encrypt(string plaintext, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = DeriveKey(password, salt);
        byte[] verifier = SHA256.HashData(key);

        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext ?? string.Empty);
        byte[] cipherBytes = new byte[plainBytes.Length];
        byte[] tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plainBytes, cipherBytes, tag);
        }

        byte[] combined = new byte[NonceSize + TagSize + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
        Buffer.BlockCopy(cipherBytes, 0, combined, NonceSize + TagSize, cipherBytes.Length);

        return (Prefix + Convert.ToBase64String(combined), Convert.ToBase64String(salt), Convert.ToBase64String(verifier));
    }

    public static (string SaltBase64, string HashBase64) CreatePasswordHash(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] key = DeriveKey(password, salt);
        byte[] verifier = SHA256.HashData(key);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(verifier));
    }

    public static bool VerifyPassword(string? saltBase64, string? hashBase64, string? password)
    {
        if (string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(hashBase64) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expectedHash = Convert.FromBase64String(hashBase64);
            byte[] key = DeriveKey(password, salt);
            byte[] actualHash = SHA256.HashData(key);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDecrypt(string? payload, string? saltBase64, string? hashBase64, string? password, out string plaintext)
    {
        plaintext = string.Empty;
        if (!VerifyPassword(saltBase64, hashBase64, password))
        {
            return false;
        }

        if (string.IsNullOrEmpty(payload))
        {
            return true;
        }

        if (!payload.StartsWith(Prefix, StringComparison.Ordinal))
        {
            plaintext = payload;
            return true;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(saltBase64!);
            byte[] key = DeriveKey(password!, salt);
            byte[] combined = Convert.FromBase64String(payload[Prefix.Length..]);
            if (combined.Length < NonceSize + TagSize)
            {
                return false;
            }

            byte[] nonce = new byte[NonceSize];
            byte[] tag = new byte[TagSize];
            byte[] cipherBytes = new byte[combined.Length - NonceSize - TagSize];
            byte[] plainBytes = new byte[cipherBytes.Length];

            Buffer.BlockCopy(combined, 0, nonce, 0, NonceSize);
            Buffer.BlockCopy(combined, NonceSize, tag, 0, TagSize);
            Buffer.BlockCopy(combined, NonceSize + TagSize, cipherBytes, 0, cipherBytes.Length);

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            plaintext = Encoding.UTF8.GetString(plainBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
}
