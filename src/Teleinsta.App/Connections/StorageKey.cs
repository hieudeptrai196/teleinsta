using System.IO;
using System.Security.Cryptography;

namespace Teleinsta.App.Connections;

/// <summary>The random key of the encrypted chat storage. Only this Windows account on this machine can read it.</summary>
public static class StorageKey
{
    /// <exception cref="CryptographicException">The key belongs to another account or machine.</exception>
    public static string GetOrCreate(string path)
    {
        if (File.Exists(path))
        {
            return Convert.ToHexStringLower(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
        }

        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
        return Convert.ToHexStringLower(key);
    }
}
