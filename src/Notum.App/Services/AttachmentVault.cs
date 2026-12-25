using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace Notum.App.Services;

/// <summary>
/// Kilidi açılmış bir notun ek anahtarları. Kilit açıkken yaşar; <see cref="Dispose"/> anahtarları bellekten siler.
/// Dosya biçimi: "NOTUMEK1" (8) | parolayla sarılmış anahtar (76) | dosya kimliği (16) | ardışık parçalar: [nonce 12][tag 16][veri ≤ 1 MB].
/// Her parça AES-256-GCM ile şifrelenir; AAD = başlık + parça sırası (int64) + son parça bayrağı.
/// Sarma anahtarı: PBKDF2-SHA256 (600.000) + HKDF ("notum-attachment-v1").
/// Metnin tuzu her kayıtta değiştiği için eklerin kendi anahtarı vardır; yoksa her kayıtta bütün ekler yeniden şifrelenirdi.
/// </summary>
public sealed class AttachmentVault : IDisposable
{
    public const string EncryptedExtension = ".notumek";

    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int WrappedSize = SaltSize + NonceSize + TagSize + KeySize;
    private const int FileIdSize = 16;
    private const int HeaderSize = 8 + WrappedSize + FileIdSize;
    internal const int ChunkSize = 1024 * 1024;
    private const int Iterations = 600_000;
    private static readonly byte[] Magic = "NOTUMEK1"u8.ToArray();
    private static readonly byte[] KeyInfo = "notum-attachment-v1"u8.ToArray();

    private readonly object _lock = new();
    /// <summary>Normally one entry; a restored backup can bring files that were wrapped separately under the same password.</summary>
    private readonly Dictionary<string, byte[]> _keys = [];
    private string? _password;
    private string? _primary;

    public AttachmentVault(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        _password = password;
    }

    private AttachmentVault(AttachmentVault source)
    {
        _password = source._password;
        _primary = source._primary;
        foreach (var (wrapped, key) in source._keys) _keys[wrapped] = CopyKey(key);
    }

    ~AttachmentVault() => Clear();

    /// <summary>Yazdırma gibi, not kilitlendikten sonra da bitmesi gereken işler için ayrı bir kopya.</summary>
    public AttachmentVault Clone()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_password is null, this);
            return new AttachmentVault(this);
        }
    }

    public void Dispose()
    {
        Clear();
        GC.SuppressFinalize(this);
    }

    private void Clear()
    {
        lock (_lock)
        {
            foreach (var key in _keys.Values) CryptographicOperations.ZeroMemory(key);
            _keys.Clear();
            _password = null;
        }
    }

    /// <summary>Dosyanın anahtarını çözer; dosya bu biçimde değilse ya da bu parolayla açılmıyorsa <c>false</c>.</summary>
    public bool TryAddKeyOf(string path)
    {
        using var stream = OpenRead(path);
        var header = new byte[HeaderSize];
        if (stream.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) != HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic)) return false;
        try
        {
            lock (_lock) GetKey(header);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public void Encrypt(Stream source, Stream destination)
    {
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        RandomNumberGenerator.Fill(header.AsSpan(8 + WrappedSize));
        using var aes = CreateEncryptor(header);
        destination.Write(header);

        byte[] current = new byte[ChunkSize], next = new byte[ChunkSize], cipher = new byte[ChunkSize];
        var nonce = new byte[NonceSize];
        var tag = new byte[TagSize];
        try
        {
            int length = source.ReadAtLeast(current, ChunkSize, throwOnEndOfStream: false);
            for (long index = 0; ; index++)
            {
                int nextLength = length == ChunkSize ? source.ReadAtLeast(next, ChunkSize, throwOnEndOfStream: false) : 0;
                RandomNumberGenerator.Fill(nonce);
                aes.Encrypt(nonce, current.AsSpan(0, length), cipher.AsSpan(0, length), tag, BuildAad(header, index, nextLength == 0));
                destination.Write(nonce);
                destination.Write(tag);
                destination.Write(cipher, 0, length);
                if (nextLength == 0) return;
                (current, next, length) = (next, current, nextLength);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(current);
            CryptographicOperations.ZeroMemory(next);
        }
    }

    /// <summary>Dosya bozuksa, kesilmişse ya da başka parolayla şifrelenmişse <see cref="CryptographicException"/> verir.</summary>
    public void Decrypt(Stream source, Stream destination)
    {
        var header = new byte[HeaderSize];
        if (source.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) != HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic))
        {
            throw new CryptographicException(L.T("Şifreli ek dosyası tanınmadı."));
        }
        AesGcm aes;
        lock (_lock) aes = new AesGcm(GetKey(header), TagSize);
        using (aes)
        {
            byte[] cipher = new byte[ChunkSize], plain = new byte[ChunkSize];
            var nonce = new byte[NonceSize];
            var tag = new byte[TagSize];
            try
            {
                for (long index = 0; ; index++)
                {
                    long left = source.Length - source.Position - NonceSize - TagSize;
                    if (left < 0) throw new CryptographicException(L.T("Şifreli ek dosyası eksik."));
                    int length = (int)Math.Min(ChunkSize, left);
                    source.ReadExactly(nonce);
                    source.ReadExactly(tag);
                    source.ReadExactly(cipher, 0, length);
                    aes.Decrypt(nonce, cipher.AsSpan(0, length), tag, plain.AsSpan(0, length), BuildAad(header, index, left == length));
                    destination.Write(plain, 0, length);
                    if (left == length) return;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    /// <summary>Çözülmüş içeriği yalnızca bellekte tutar; akış kapanınca içerik silinir.</summary>
    public Stream OpenDecrypted(string path)
    {
        using var source = OpenRead(path);
        // Sized up front: a growing buffer would leave copies behind that nobody clears.
        var plain = new ClearingStream((int)Math.Clamp(source.Length, 1, int.MaxValue / 2));
        try
        {
            Decrypt(source, plain);
            plain.Position = 0;
            return plain;
        }
        catch
        {
            plain.Dispose();
            throw;
        }
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private AesGcm CreateEncryptor(byte[] header)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_password is null, this);
            if (_primary is null)
            {
                var key = GC.AllocateUninitializedArray<byte>(KeySize, pinned: true);
                RandomNumberGenerator.Fill(key);
                var wrapped = Wrap(key, _password);
                _primary = Convert.ToBase64String(wrapped);
                _keys[_primary] = key;
            }
            Convert.FromBase64String(_primary).CopyTo(header, 8);
            return new AesGcm(_keys[_primary], TagSize);
        }
    }

    private byte[] GetKey(byte[] header)
    {
        ObjectDisposedException.ThrowIf(_password is null, this);
        var wrapped = header.AsSpan(8, WrappedSize).ToArray();
        var id = Convert.ToBase64String(wrapped);
        if (_keys.TryGetValue(id, out var known)) return known;

        var key = GC.AllocateUninitializedArray<byte>(KeySize, pinned: true);
        var wrappingKey = DeriveWrappingKey(_password, wrapped.AsSpan(0, SaltSize).ToArray());
        try
        {
            using var aes = new AesGcm(wrappingKey, TagSize);
            aes.Decrypt(wrapped.AsSpan(SaltSize, NonceSize), wrapped.AsSpan(SaltSize + NonceSize + TagSize), wrapped.AsSpan(SaltSize + NonceSize, TagSize), key, Magic);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
        _keys[id] = key;
        _primary ??= id;
        return key;
    }

    private static byte[] Wrap(byte[] key, string password)
    {
        var wrapped = new byte[WrappedSize];
        RandomNumberGenerator.Fill(wrapped.AsSpan(0, SaltSize + NonceSize));
        var wrappingKey = DeriveWrappingKey(password, wrapped.AsSpan(0, SaltSize).ToArray());
        try
        {
            using var aes = new AesGcm(wrappingKey, TagSize);
            aes.Encrypt(wrapped.AsSpan(SaltSize, NonceSize), key, wrapped.AsSpan(SaltSize + NonceSize + TagSize), wrapped.AsSpan(SaltSize + NonceSize, TagSize), Magic);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
        return wrapped;
    }

    private static byte[] DeriveWrappingKey(string password, byte[] salt)
    {
        var ikm = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, salt, KeyInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static byte[] CopyKey(byte[] key)
    {
        var copy = GC.AllocateUninitializedArray<byte>(KeySize, pinned: true);
        key.CopyTo(copy, 0);
        return copy;
    }

    private static byte[] BuildAad(byte[] header, long index, bool isFinal)
    {
        var aad = new byte[HeaderSize + 9];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteInt64LittleEndian(aad.AsSpan(HeaderSize, 8), index);
        aad[^1] = isFinal ? (byte)1 : (byte)0;
        return aad;
    }

    private sealed class ClearingStream(int capacity) : MemoryStream(capacity)
    {
        protected override void Dispose(bool disposing)
        {
            CryptographicOperations.ZeroMemory(GetBuffer());
            base.Dispose(disposing);
        }
    }
}
