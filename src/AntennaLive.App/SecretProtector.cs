using System.Security.Cryptography;

namespace AntennaLive.App;

internal sealed class SecretProtector
{
    public byte[] Protect(byte[] plain, DataProtectionScope scope = DataProtectionScope.CurrentUser) =>
        ProtectedData.Protect(plain, null, scope);

    public byte[] Unprotect(byte[] cipher, DataProtectionScope scope = DataProtectionScope.CurrentUser) =>
        ProtectedData.Unprotect(cipher, null, scope);
}
