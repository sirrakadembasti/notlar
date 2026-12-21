using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Notum.App.Data;

namespace Notum.App.Services.Sync;

public sealed class DpapiSecretStore : ISecretStore
{
    private const string KeyPrefix = "Secret_";
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("Notum.Desktop.SyncSecrets.v1");

    private readonly ISettingsRepository _settingsRepo;

    public DpapiSecretStore(ISettingsRepository settingsRepo)
    {
        _settingsRepo = settingsRepo;
    }

    public async Task SetSecretAsync(string key, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(plaintext);

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            var protectedBytes = Protect(plainBytes);
            await _settingsRepo.SetAsync(KeyPrefix + key.Trim(), Convert.ToBase64String(protectedBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public async Task<string?> GetSecretAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var encoded = await _settingsRepo.GetAsync(KeyPrefix + key.Trim(), string.Empty);
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return null;
        }

        byte[]? protectedBytes = null;
        byte[]? plainBytes = null;
        try
        {
            protectedBytes = Convert.FromBase64String(encoded);
            plainBytes = Unprotect(protectedBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex) when (ex is FormatException or Win32Exception or CryptographicException)
        {
            AppLogger.LogError($"DpapiSecretStore.GetSecret({key})", ex);
            return null;
        }
        finally
        {
            if (plainBytes is not null) CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public Task RemoveSecretAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _settingsRepo.SetAsync(KeyPrefix + key.Trim(), string.Empty);
    }

    private static byte[] Protect(byte[] plaintext) =>
        RunDpapi(plaintext, protect: true);

    private static byte[] Unprotect(byte[] ciphertext) =>
        RunDpapi(ciphertext, protect: false);

    private static byte[] RunDpapi(byte[] input, bool protect)
    {
        var inputBlob = new DATA_BLOB();
        var entropyBlob = new DATA_BLOB();
        var outputBlob = new DATA_BLOB();

        try
        {
            inputBlob.cbData = input.Length;
            inputBlob.pbData = Marshal.AllocHGlobal(Math.Max(1, input.Length));
            if (input.Length > 0)
            {
                Marshal.Copy(input, 0, inputBlob.pbData, input.Length);
            }

            entropyBlob.cbData = AppEntropy.Length;
            entropyBlob.pbData = Marshal.AllocHGlobal(AppEntropy.Length);
            Marshal.Copy(AppEntropy, 0, entropyBlob.pbData, AppEntropy.Length);

            bool ok = protect
                ? CryptProtectData(ref inputBlob, "Notum", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref outputBlob)
                : CryptUnprotectData(ref inputBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref outputBlob);

            if (!ok)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var output = new byte[outputBlob.cbData];
            if (outputBlob.cbData > 0)
            {
                Marshal.Copy(outputBlob.pbData, output, 0, outputBlob.cbData);
            }
            return output;
        }
        finally
        {
            if (inputBlob.pbData != IntPtr.Zero)
            {
                ZeroAndFreeHGlobal(inputBlob.pbData, inputBlob.cbData);
            }
            if (entropyBlob.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(entropyBlob.pbData);
            }
            if (outputBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outputBlob.pbData);
            }
        }
    }

    private static void ZeroAndFreeHGlobal(IntPtr ptr, int length)
    {
        if (length > 0)
        {
            var zeros = new byte[length];
            Marshal.Copy(zeros, 0, ptr, length);
        }
        Marshal.FreeHGlobal(ptr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
