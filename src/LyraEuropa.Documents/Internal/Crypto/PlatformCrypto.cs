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
    // Imposed by the PDF standard (ISO 32000-1 §7.6, security handler of revisions 2 to 4): the keys of a file protected with RC4 or
    // AES-128 are derived with MD5, and it cannot be opened otherwise. Only read: the package protects new files with AES-256 alone.
    public static byte[] Md5(ReadOnlySpan<byte> data) => MD5.HashData(data);

    public static byte[] Sha256(ReadOnlySpan<byte> data) => SHA256.HashData(data);

    public static byte[] Sha384(ReadOnlySpan<byte> data) => SHA384.HashData(data);

    public static byte[] Sha512(ReadOnlySpan<byte> data) => SHA512.HashData(data);

    // Imposed by the PDF standard (ISO 32000-2 §7.6, algorithms 10 and 13): the /Perms entry of a file protected with AES-256 is one
    // block of 16 bytes, encrypted in ECB mode without padding. One block repeats nothing; strings and streams use CBC mode.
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
