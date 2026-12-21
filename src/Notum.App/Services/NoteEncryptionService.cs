using System.Security.Cryptography;
using System.Text;

namespace Notum.App.Services;

public static class NoteEncryptionService
{
    private const string PrefixV1 = "ENCv1:";
    private const string PrefixV2 = "ENCv2:";
    private const string HashPrefixV2 = "V2:";
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int IterationsV1 = 100_000;
    private const int IterationsV2 = 600_000;

    public static (string Payload, string SaltBase64, string HashBase64) Encrypt(
        string plaintext,
        string password,
        string? associatedData = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var (encKey, authVerifier) = DeriveV2Keys(password, salt);
        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext ?? string.Empty);
        byte[] cipherBytes = new byte[plainBytes.Length];
        byte[] tag = new byte[TagSize];
        byte[] aad = BuildV2Aad(associatedData);

        try
        {
            using (var aes = new AesGcm(encKey, TagSize))
            {
                aes.Encrypt(nonce, plainBytes, cipherBytes, tag, aad);
            }

            byte[] combined = new byte[NonceSize + TagSize + cipherBytes.Length];
            Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
            Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
            Buffer.BlockCopy(cipherBytes, 0, combined, NonceSize + TagSize, cipherBytes.Length);

            return (
                PrefixV2 + Convert.ToBase64String(combined),
                Convert.ToBase64String(salt),
                HashPrefixV2 + Convert.ToBase64String(authVerifier));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
            CryptographicOperations.ZeroMemory(authVerifier);
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    internal static (string Payload, string SaltBase64, string HashBase64) EncryptLegacyV1ForTest(string plaintext, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = DeriveKeyV1(password, salt);
        byte[] verifier = SHA256.HashData(key);
        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext ?? string.Empty);
        byte[] cipherBytes = new byte[plainBytes.Length];
        byte[] tag = new byte[TagSize];

        try
        {
            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plainBytes, cipherBytes, tag);
            }

            byte[] combined = new byte[NonceSize + TagSize + cipherBytes.Length];
            Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
            Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
            Buffer.BlockCopy(cipherBytes, 0, combined, NonceSize + TagSize, cipherBytes.Length);

            return (PrefixV1 + Convert.ToBase64String(combined), Convert.ToBase64String(salt), Convert.ToBase64String(verifier));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(verifier);
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public static (string SaltBase64, string HashBase64) CreatePasswordHash(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        var (encKey, authVerifier) = DeriveV2Keys(password, salt);
        try
        {
            return (Convert.ToBase64String(salt), HashPrefixV2 + Convert.ToBase64String(authVerifier));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
            CryptographicOperations.ZeroMemory(authVerifier);
        }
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
            if (hashBase64.StartsWith(HashPrefixV2, StringComparison.Ordinal))
            {
                byte[] expectedHash = Convert.FromBase64String(hashBase64[HashPrefixV2.Length..]);
                var (encKey, authVerifier) = DeriveV2Keys(password, salt);
                try
                {
                    return CryptographicOperations.FixedTimeEquals(authVerifier, expectedHash);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(encKey);
                    CryptographicOperations.ZeroMemory(authVerifier);
                }
            }
            else
            {
                byte[] expectedHash = Convert.FromBase64String(hashBase64);
                byte[] key = DeriveKeyV1(password, salt);
                byte[] actualHash = SHA256.HashData(key);
                try
                {
                    return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                    CryptographicOperations.ZeroMemory(actualHash);
                }
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDecrypt(
        string? payload,
        string? saltBase64,
        string? hashBase64,
        string? password,
        out string plaintext,
        string? associatedData = null)
    {
        plaintext = string.Empty;
        if (string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(hashBase64) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        if (string.IsNullOrEmpty(payload))
        {
            return VerifyPassword(saltBase64, hashBase64, password);
        }

        if (payload.StartsWith(PrefixV2, StringComparison.Ordinal))
        {
            return TryDecryptV2(payload, saltBase64, hashBase64, password, associatedData, out plaintext);
        }

        if (payload.StartsWith(PrefixV1, StringComparison.Ordinal))
        {
            return TryDecryptV1(payload, saltBase64, hashBase64, password, out plaintext);
        }

        // Reject unknown or unencrypted payloads on locked notes instead of returning plaintext silently.
        return false;
    }

    private static bool TryDecryptV2(
        string payload,
        string saltBase64,
        string hashBase64,
        string password,
        string? associatedData,
        out string plaintext)
    {
        plaintext = string.Empty;
        byte[]? encKey = null;
        byte[]? authVerifier = null;
        byte[]? plainBytes = null;

        try
        {
            if (!hashBase64.StartsWith(HashPrefixV2, StringComparison.Ordinal))
            {
                return false;
            }

            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expectedHash = Convert.FromBase64String(hashBase64[HashPrefixV2.Length..]);
            (encKey, authVerifier) = DeriveV2Keys(password, salt);

            if (!CryptographicOperations.FixedTimeEquals(authVerifier, expectedHash))
            {
                return false;
            }

            byte[] combined = Convert.FromBase64String(payload[PrefixV2.Length..]);
            if (combined.Length < NonceSize + TagSize)
            {
                return false;
            }

            byte[] nonce = new byte[NonceSize];
            byte[] tag = new byte[TagSize];
            byte[] cipherBytes = new byte[combined.Length - NonceSize - TagSize];
            plainBytes = new byte[cipherBytes.Length];

            Buffer.BlockCopy(combined, 0, nonce, 0, NonceSize);
            Buffer.BlockCopy(combined, NonceSize, tag, 0, TagSize);
            Buffer.BlockCopy(combined, NonceSize + TagSize, cipherBytes, 0, cipherBytes.Length);

            using var aes = new AesGcm(encKey, TagSize);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes, BuildV2Aad(associatedData));
            plaintext = Encoding.UTF8.GetString(plainBytes);
            return true;
        }
        catch
        {
            plaintext = string.Empty;
            return false;
        }
        finally
        {
            if (encKey is not null) CryptographicOperations.ZeroMemory(encKey);
            if (authVerifier is not null) CryptographicOperations.ZeroMemory(authVerifier);
            if (plainBytes is not null) CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static bool TryDecryptV1(
        string payload,
        string saltBase64,
        string hashBase64,
        string password,
        out string plaintext)
    {
        plaintext = string.Empty;
        byte[]? key = null;
        byte[]? actualHash = null;
        byte[]? plainBytes = null;

        try
        {
            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expectedHash = Convert.FromBase64String(hashBase64);
            key = DeriveKeyV1(password, salt);
            actualHash = SHA256.HashData(key);

            if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            {
                return false;
            }

            byte[] combined = Convert.FromBase64String(payload[PrefixV1.Length..]);
            if (combined.Length < NonceSize + TagSize)
            {
                return false;
            }

            byte[] nonce = new byte[NonceSize];
            byte[] tag = new byte[TagSize];
            byte[] cipherBytes = new byte[combined.Length - NonceSize - TagSize];
            plainBytes = new byte[cipherBytes.Length];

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
            plaintext = string.Empty;
            return false;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (actualHash is not null) CryptographicOperations.ZeroMemory(actualHash);
            if (plainBytes is not null) CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static readonly byte[] EncInfoV2 = "notum-enc-v2"u8.ToArray();
    private static readonly byte[] AuthInfoV2 = "notum-auth-v2"u8.ToArray();

    private static (byte[] EncKey, byte[] AuthVerifier) DeriveV2Keys(string password, byte[] salt)
    {
        byte[] ikm = Rfc2898DeriveBytes.Pbkdf2(password, salt, IterationsV2, HashAlgorithmName.SHA256, KeySize);
        try
        {
            byte[] encKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, salt, EncInfoV2);
            byte[] authVerifier = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, salt, AuthInfoV2);
            return (encKey, authVerifier);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static byte[] DeriveKeyV1(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, IterationsV1, HashAlgorithmName.SHA256, KeySize);

    private static byte[] BuildV2Aad(string? associatedData) =>
        string.IsNullOrEmpty(associatedData)
            ? Encoding.UTF8.GetBytes("ENCv2")
            : Encoding.UTF8.GetBytes($"ENCv2:{associatedData}");
}
