using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace Notum.App.Services;

/// <summary>
/// Notum şifreli yedek zarfı (<c>.notumbak</c>).
/// Biçim: "NOTUMBAK" (8) | sürüm (1) | salt (16) | parça boyutu (int32 LE) |
/// ardışık parçalar: [düz metin uzunluğu int32 LE][nonce 12][tag 16][şifreli veri].
/// Her parça AES-256-GCM ile şifrelenir; AAD = başlık + parça indeksi (int64) + son-parça bayrağı.
/// Böylece parça kesme, yeniden sıralama ve dosya sonu kırpma saldırıları doğrulama hatası üretir.
/// Anahtar: PBKDF2-SHA256 (600.000 iterasyon) + HKDF ("notum-backup-v1").
/// </summary>
public static class BackupEncryptionService
{
    public const string EncryptedExtension = ".notumbak";

    private static readonly byte[] Magic = "NOTUMBAK"u8.ToArray();
    private static readonly byte[] KeyInfo = "notum-backup-v1"u8.ToArray();
    private const byte FormatVersion = 1;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;
    private const int DefaultChunkSize = 1024 * 1024;
    private const int MaxChunkSize = 16 * 1024 * 1024;
    private const int HeaderSize = 8 + 1 + SaltSize + 4;

    public static bool IsEncryptedBackup(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> head = stackalloc byte[8];
            return fs.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && head.SequenceEqual(Magic);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task EncryptFileAsync(string sourcePath, string destinationPath, string password, int chunkSize = DefaultChunkSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (chunkSize <= 0 || chunkSize > MaxChunkSize) throw new ArgumentOutOfRangeException(nameof(chunkSize));

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] header = BuildHeader(salt, chunkSize);
        byte[] key = DeriveKey(password, salt);
        var tempPath = destinationPath + ".tmp";

        try
        {
            await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var aes = new AesGcm(key, TagSize))
            {
                await dst.WriteAsync(header);

                var current = new byte[chunkSize];
                var next = new byte[chunkSize];
                int currentLen = await src.ReadAtLeastAsync(current, chunkSize, throwOnEndOfStream: false);
                long index = 0;

                while (true)
                {
                    int nextLen = currentLen == chunkSize
                        ? await src.ReadAtLeastAsync(next, chunkSize, throwOnEndOfStream: false)
                        : 0;
                    bool isFinal = nextLen == 0;

                    var nonce = RandomNumberGenerator.GetBytes(NonceSize);
                    var tag = new byte[TagSize];
                    var cipher = new byte[currentLen];
                    aes.Encrypt(nonce, current.AsSpan(0, currentLen), cipher, tag, BuildAad(header, index, isFinal));

                    var lenBytes = new byte[4];
                    BinaryPrimitives.WriteInt32LittleEndian(lenBytes, currentLen);
                    await dst.WriteAsync(lenBytes);
                    await dst.WriteAsync(nonce);
                    await dst.WriteAsync(tag);
                    await dst.WriteAsync(cipher);

                    CryptographicOperations.ZeroMemory(current);
                    if (isFinal) break;

                    (current, next) = (next, current);
                    currentLen = nextLen;
                    index++;
                }

                await dst.FlushAsync();
            }

            File.Move(tempPath, destinationPath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Şifreli yedeği çözer. Parola hatalıysa veya dosya kurcalanmışsa <see cref="CryptographicException"/> fırlatır
    /// ve hedefte kısmi dosya bırakmaz.
    /// </summary>
    public static async Task DecryptFileAsync(string sourcePath, string destinationPath, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        byte[]? key = null;
        try
        {
            await using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var header = new byte[HeaderSize];
            if (await src.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false) != HeaderSize
                || !header.AsSpan(0, 8).SequenceEqual(Magic))
            {
                throw new InvalidDataException(L.T("Dosya geçerli bir Notum şifreli yedeği değil."));
            }
            if (header[8] != FormatVersion)
            {
                throw new InvalidDataException(L.F($"Desteklenmeyen şifreli yedek sürümü: {header[8]}."));
            }

            var salt = header.AsSpan(9, SaltSize).ToArray();
            int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9 + SaltSize, 4));
            if (chunkSize <= 0 || chunkSize > MaxChunkSize)
            {
                throw new InvalidDataException(L.T("Şifreli yedek başlığı bozuk."));
            }

            key = DeriveKey(password, salt);
            await using var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            using var aes = new AesGcm(key, TagSize);

            var lenBytes = new byte[4];
            var nonce = new byte[NonceSize];
            var tag = new byte[TagSize];
            long index = 0;
            bool sawFinal = false;

            while (await src.ReadAtLeastAsync(lenBytes, 4, throwOnEndOfStream: false) is int read && read > 0)
            {
                if (read != 4) throw new CryptographicException(L.T("Şifreli yedek eksik veya bozuk."));
                int len = BinaryPrimitives.ReadInt32LittleEndian(lenBytes);
                if (len < 0 || len > chunkSize) throw new CryptographicException(L.T("Şifreli yedek parça boyutu geçersiz."));

                var cipher = new byte[len];
                if (await src.ReadAtLeastAsync(nonce, NonceSize, throwOnEndOfStream: false) != NonceSize
                    || await src.ReadAtLeastAsync(tag, TagSize, throwOnEndOfStream: false) != TagSize
                    || await src.ReadAtLeastAsync(cipher, len, throwOnEndOfStream: false) != len)
                {
                    throw new CryptographicException(L.T("Şifreli yedek eksik veya bozuk."));
                }

                bool isFinal = src.Position == src.Length;
                var plain = new byte[len];
                try
                {
                    aes.Decrypt(nonce, cipher, tag, plain, BuildAad(header, index, isFinal));
                    await dst.WriteAsync(plain);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }

                index++;
                if (isFinal)
                {
                    sawFinal = true;
                    break;
                }
            }

            if (!sawFinal)
            {
                throw new CryptographicException(L.T("Şifreli yedek eksik veya bozuk."));
            }
        }
        catch
        {
            TryDelete(destinationPath);
            throw;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] BuildHeader(byte[] salt, int chunkSize)
    {
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        header[8] = FormatVersion;
        salt.CopyTo(header, 9);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(9 + SaltSize, 4), chunkSize);
        return header;
    }

    private static byte[] BuildAad(byte[] header, long index, bool isFinal)
    {
        var aad = new byte[header.Length + 8 + 1];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteInt64LittleEndian(aad.AsSpan(header.Length, 8), index);
        aad[^1] = isFinal ? (byte)1 : (byte)0;
        return aad;
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        byte[] ikm = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, salt, KeyInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
