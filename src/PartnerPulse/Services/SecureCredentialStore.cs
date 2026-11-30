using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PartnerPulse.Models;

namespace PartnerPulse.Services;

/// <summary>
/// Encrypts and decrypts Partner Center credentials locally using Windows DPAPI (crypt32.dll).
/// </summary>
public sealed class SecureCredentialStore
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] EntropyBytes = Encoding.UTF8.GetBytes("PartnerPulse.Credentials.v1");

    private readonly string _storagePath;

    public SecureCredentialStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            _storagePath = customPath;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _storagePath = Path.Combine(localAppData, "PartnerPulse", "credentials.dpapi");
        }
    }

    public string StoragePath => _storagePath;
    private string SnapshotCachePath => Path.ChangeExtension(_storagePath, ".snapshot.json");
    private string SupportEmailPath => Path.ChangeExtension(_storagePath, ".email.txt");
    private string FavoriteProductPath => Path.ChangeExtension(_storagePath, ".favorite.txt");

    public bool HasSavedCredentials() => File.Exists(_storagePath);

    public void SaveSupportEmail(string email)
    {
        try
        {
            var dir = Path.GetDirectoryName(SupportEmailPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(SupportEmailPath, (email ?? string.Empty).Trim(), Encoding.UTF8);
        }
        catch
        {
            // Non-fatal persistence failure.
        }
    }

    public string LoadSupportEmail()
    {
        try
        {
            if (!File.Exists(SupportEmailPath)) return string.Empty;
            return File.ReadAllText(SupportEmailPath, Encoding.UTF8).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    public void SaveFavoriteProductId(string productId)
    {
        try
        {
            var dir = Path.GetDirectoryName(FavoriteProductPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FavoriteProductPath, (productId ?? string.Empty).Trim(), Encoding.UTF8);
        }
        catch
        {
            // Non-fatal persistence failure.
        }
    }

    public string LoadFavoriteProductId()
    {
        try
        {
            if (!File.Exists(FavoriteProductPath)) return string.Empty;
            return File.ReadAllText(FavoriteProductPath, Encoding.UTF8).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    public void SaveCachedSnapshot(DashboardSnapshot snapshot)
    {
        try
        {
            var dir = Path.GetDirectoryName(SnapshotCachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(snapshot);
            File.WriteAllText(SnapshotCachePath, json, Encoding.UTF8);
        }
        catch
        {
            // Non-fatal cache write failure.
        }
    }

    public DashboardSnapshot? LoadCachedSnapshot()
    {
        try
        {
            if (!File.Exists(SnapshotCachePath)) return null;
            var json = File.ReadAllText(SnapshotCachePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<DashboardSnapshot>(json);
        }
        catch
        {
            return null;
        }
    }

    public void Save(PartnerCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        var dir = Path.GetDirectoryName(_storagePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(credentials);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encrypted = Protect(plainBytes);
        File.WriteAllBytes(_storagePath, encrypted);
    }

    public PartnerCredentials? Load()
    {
        if (!File.Exists(_storagePath))
        {
            return null;
        }

        var encrypted = File.ReadAllBytes(_storagePath);
        if (encrypted.Length == 0)
        {
            return null;
        }

        var plainBytes = Unprotect(encrypted);
        var json = Encoding.UTF8.GetString(plainBytes);
        return JsonSerializer.Deserialize<PartnerCredentials>(json);
    }

    public void Delete()
    {
        if (File.Exists(_storagePath))
        {
            File.Delete(_storagePath);
        }
        if (File.Exists(SnapshotCachePath))
        {
            File.Delete(SnapshotCachePath);
        }
        if (File.Exists(SupportEmailPath))
        {
            File.Delete(SupportEmailPath);
        }
        if (File.Exists(FavoriteProductPath))
        {
            File.Delete(FavoriteProductPath);
        }
    }

    private static byte[] Protect(byte[] plainBytes)
    {
        var inBlob = default(DataBlob);
        var entropyBlob = default(DataBlob);
        var outBlob = default(DataBlob);

        try
        {
            inBlob = CreateBlob(plainBytes);
            entropyBlob = CreateBlob(EntropyBytes);

            if (!CryptProtectData(
                ref inBlob,
                "PartnerPulse Credentials",
                ref entropyBlob,
                IntPtr.Zero,
                IntPtr.Zero,
                CryptProtectUiForbidden,
                out outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptProtectData failed (Win32={Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeBlob(ref inBlob);
            FreeBlob(ref entropyBlob);
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    private static byte[] Unprotect(byte[] encryptedBytes)
    {
        var inBlob = default(DataBlob);
        var entropyBlob = default(DataBlob);
        var outBlob = default(DataBlob);

        try
        {
            inBlob = CreateBlob(encryptedBytes);
            entropyBlob = CreateBlob(EntropyBytes);

            if (!CryptUnprotectData(
                ref inBlob,
                IntPtr.Zero,
                ref entropyBlob,
                IntPtr.Zero,
                IntPtr.Zero,
                CryptProtectUiForbidden,
                out outBlob))
            {
                throw new InvalidOperationException($"DPAPI CryptUnprotectData failed (Win32={Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeBlob(ref inBlob);
            FreeBlob(ref entropyBlob);
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    private static DataBlob CreateBlob(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return new DataBlob { cbData = 0, pbData = IntPtr.Zero };
        }

        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeBlob(ref DataBlob blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.pbData);
            blob.pbData = IntPtr.Zero;
            blob.cbData = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
