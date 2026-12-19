// SPDX-License-Identifier: EUPL-1.2
using System.Runtime.Versioning;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The single entry point of the package for hashing (MD5, SHA-256, SHA-384, SHA-512) and the AES block cipher
/// (ECB without padding, CBC with or without PKCS#7 padding). It calls the platform implementation, except in the
/// browser, where the platform refuses AES and MD5: there it runs the managed implementations of this folder, which
/// give the same bytes. Tests force the managed path for the current flow of execution with <see cref="UseManaged"/>.
/// Errors follow the platform: an invalid key size, a partial block to decrypt or a bad PKCS#7 padding throw
/// <see cref="System.Security.Cryptography.CryptographicException"/>; a partial block to encrypt without padding or an
/// initialisation vector that is not 16 bytes throws <see cref="ArgumentException"/>.
/// </summary>
internal static class DocumentCrypto
{
    private static readonly AsyncLocal<bool> ForcedManaged = new();

    /// <summary>True when the managed implementations run: in the browser, or inside a <see cref="UseManaged"/> scope.</summary>
    public static bool UsesManaged => !UsesPlatform;

    // True only outside the browser and outside a UseManaged scope: the guard every platform call sits behind.
    [UnsupportedOSPlatformGuard("browser")]
    private static bool UsesPlatform => !ForcedManaged.Value && !OperatingSystem.IsBrowser();

    /// <summary>Forces the managed implementations for the current flow of execution (thread or async flow) until the
    /// returned scope is disposed; parallel flows are not affected.</summary>
    public static IDisposable UseManaged()
    {
        var scope = new ManagedScope(ForcedManaged, ForcedManaged.Value);
        ForcedManaged.Value = true;
        return scope;
    }

    public static byte[] Md5(ReadOnlySpan<byte> data) => UsesPlatform ? PlatformCrypto.Md5(data) : ManagedMd5.Hash(data);

    public static byte[] Sha256(ReadOnlySpan<byte> data) => UsesPlatform ? PlatformCrypto.Sha256(data) : ManagedSha256.Hash(data);

    public static byte[] Sha384(ReadOnlySpan<byte> data) => UsesPlatform ? PlatformCrypto.Sha384(data) : ManagedSha512.Hash384(data);

    public static byte[] Sha512(ReadOnlySpan<byte> data) => UsesPlatform ? PlatformCrypto.Sha512(data) : ManagedSha512.Hash512(data);

    /// <summary>AES in ECB mode without padding: <paramref name="data"/> must be a whole number of 16-byte blocks.</summary>
    public static byte[] AesEcbEncrypt(byte[] key, ReadOnlySpan<byte> data) =>
        UsesPlatform ? PlatformCrypto.AesEcbEncrypt(key, data) : new ManagedAes(key).EncryptEcb(data);

    /// <summary>The inverse of <see cref="AesEcbEncrypt"/>.</summary>
    public static byte[] AesEcbDecrypt(byte[] key, ReadOnlySpan<byte> data) =>
        UsesPlatform ? PlatformCrypto.AesEcbDecrypt(key, data) : new ManagedAes(key).DecryptEcb(data);

    /// <summary>AES in CBC mode, with PKCS#7 padding or without padding (then <paramref name="data"/> must be a whole
    /// number of 16-byte blocks). The initialisation vector is not prepended to the result.</summary>
    public static byte[] AesCbcEncrypt(byte[] key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7) =>
        UsesPlatform ? PlatformCrypto.AesCbcEncrypt(key, iv, data, pkcs7) : new ManagedAes(key).EncryptCbc(iv, data, pkcs7);

    /// <summary>The inverse of <see cref="AesCbcEncrypt"/>; with <paramref name="pkcs7"/>, a bad padding throws.</summary>
    public static byte[] AesCbcDecrypt(byte[] key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7) =>
        UsesPlatform ? PlatformCrypto.AesCbcDecrypt(key, iv, data, pkcs7) : new ManagedAes(key).DecryptCbc(iv, data, pkcs7);

    // Restores the flag it was given, so the scope needs nothing from its owner.
    private sealed class ManagedScope(AsyncLocal<bool> flag, bool previous) : IDisposable
    {
        public void Dispose() => flag.Value = previous;
    }
}
