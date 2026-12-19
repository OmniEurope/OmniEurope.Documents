// SPDX-License-Identifier: EUPL-1.2
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The platform's hashes and AES, the only place of the package that calls them. Reached only through
/// <see cref="DocumentCrypto"/>, never in the browser, where the platform refuses AES and MD5.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal static class PlatformCrypto
{
    public static byte[] Md5(ReadOnlySpan<byte> data) => MD5.HashData(data);

    public static byte[] Sha256(ReadOnlySpan<byte> data) => SHA256.HashData(data);

    public static byte[] Sha384(ReadOnlySpan<byte> data) => SHA384.HashData(data);

    public static byte[] Sha512(ReadOnlySpan<byte> data) => SHA512.HashData(data);

    public static byte[] AesEcbEncrypt(byte[] key, ReadOnlySpan<byte> data)
    {
        using var aes = Create(key);
        return aes.EncryptEcb(data, PaddingMode.None);
    }

    public static byte[] AesEcbDecrypt(byte[] key, ReadOnlySpan<byte> data)
    {
        using var aes = Create(key);
        return aes.DecryptEcb(data, PaddingMode.None);
    }

    public static byte[] AesCbcEncrypt(byte[] key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7)
    {
        using var aes = Create(key);
        return aes.EncryptCbc(data, iv, pkcs7 ? PaddingMode.PKCS7 : PaddingMode.None);
    }

    public static byte[] AesCbcDecrypt(byte[] key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7)
    {
        using var aes = Create(key);
        return aes.DecryptCbc(data, iv, pkcs7 ? PaddingMode.PKCS7 : PaddingMode.None);
    }

    private static Aes Create(byte[] key)
    {
        var aes = Aes.Create();
        aes.Key = key;
        return aes;
    }
}
