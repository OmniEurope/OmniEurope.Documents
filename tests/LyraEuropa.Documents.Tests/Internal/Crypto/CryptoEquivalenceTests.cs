// SPDX-License-Identifier: EUPL-1.2
using System.Security.Cryptography;
using LyraEuropa.Documents.Internal.Crypto;

namespace LyraEuropa.Documents.Tests.Internal.Crypto;

/// <summary>
/// The managed hashes and AES give the platform's bytes on random data (a fixed seed), at every length from 0 to
/// 1000 for the hashes, across the padding boundaries of 64 and 128-byte blocks, and at aligned and unaligned
/// lengths for AES; each side decrypts what the other encrypted, and both refuse the same malformed input. The
/// <see cref="DocumentCrypto.UseManaged"/> scope is local to its flow of execution.
/// </summary>
public sealed class CryptoEquivalenceTests
{
    private static readonly int[] KeySizes = [16, 24, 32];

    private static T Managed<T>(Func<T> action)
    {
        using var scope = DocumentCrypto.UseManaged();
        Assert.True(DocumentCrypto.UsesManaged);
        return action();
    }

    private static T Platform<T>(Func<T> action)
    {
        Assert.False(DocumentCrypto.UsesManaged);
        return action();
    }

    private static byte[] Bytes(Random random, int length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    [Fact]
    public void Hashes_match_the_platform_at_every_length_up_to_1000()
    {
        var random = new Random(1321);
        for (var length = 0; length <= 1000; length++)
        {
            var data = Bytes(random, length);
            Assert.Equal(Platform(() => DocumentCrypto.Md5(data)), Managed(() => DocumentCrypto.Md5(data)));
            Assert.Equal(Platform(() => DocumentCrypto.Sha256(data)), Managed(() => DocumentCrypto.Sha256(data)));
            Assert.Equal(Platform(() => DocumentCrypto.Sha384(data)), Managed(() => DocumentCrypto.Sha384(data)));
            Assert.Equal(Platform(() => DocumentCrypto.Sha512(data)), Managed(() => DocumentCrypto.Sha512(data)));
        }
    }

    [Fact]
    public void Ecb_and_unpadded_cbc_match_the_platform_on_whole_blocks()
    {
        var random = new Random(197);
        foreach (var keySize in KeySizes)
        {
            for (var blocks = 0; blocks <= 40; blocks++)
            {
                var (key, iv, data) = (Bytes(random, keySize), Bytes(random, 16), Bytes(random, blocks * 16));
                var ecb = Platform(() => DocumentCrypto.AesEcbEncrypt(key, data));
                var cbc = Platform(() => DocumentCrypto.AesCbcEncrypt(key, iv, data, pkcs7: false));

                Assert.Equal(ecb, Managed(() => DocumentCrypto.AesEcbEncrypt(key, data)));
                Assert.Equal(data, Managed(() => DocumentCrypto.AesEcbDecrypt(key, ecb)));
                Assert.Equal(cbc, Managed(() => DocumentCrypto.AesCbcEncrypt(key, iv, data, pkcs7: false)));
                Assert.Equal(data, Managed(() => DocumentCrypto.AesCbcDecrypt(key, iv, cbc, pkcs7: false)));
            }
        }
    }

    [Fact]
    public void Padded_cbc_matches_the_platform_at_random_lengths_both_ways()
    {
        var random = new Random(38);
        foreach (var keySize in KeySizes)
        {
            for (var round = 0; round < 120; round++)
            {
                var length = round < 40 ? round : random.Next(0, 1001);
                var (key, iv, data) = (Bytes(random, keySize), Bytes(random, 16), Bytes(random, length));
                var platform = Platform(() => DocumentCrypto.AesCbcEncrypt(key, iv, data, pkcs7: true));
                var managed = Managed(() => DocumentCrypto.AesCbcEncrypt(key, iv, data, pkcs7: true));

                Assert.Equal(platform, managed);
                Assert.Equal(data, Managed(() => DocumentCrypto.AesCbcDecrypt(key, iv, platform, pkcs7: true)));
                Assert.Equal(data, Platform(() => DocumentCrypto.AesCbcDecrypt(key, iv, managed, pkcs7: true)));
            }
        }
    }

    [Fact]
    public void Malformed_input_is_refused_as_the_platform_refuses_it()
    {
        var key = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var iv = new byte[16];
        var badPadding = Platform(() => DocumentCrypto.AesEcbEncrypt(key, Enumerable.Repeat((byte)0x11, 16).ToArray()));
        Action[] cases =
        [
            () => DocumentCrypto.AesEcbEncrypt(new byte[15], new byte[16]),
            () => DocumentCrypto.AesEcbEncrypt(key, new byte[17]),
            () => DocumentCrypto.AesCbcDecrypt(key, iv, new byte[20], pkcs7: true),
            () => DocumentCrypto.AesCbcDecrypt(key, new byte[16], badPadding, pkcs7: true),
            () => DocumentCrypto.AesCbcDecrypt(key, iv, [], pkcs7: true),
        ];

        foreach (var action in cases)
        {
            var platform = Assert.ThrowsAny<Exception>(() => Platform(() => { action(); return 0; }));
            var managed = Assert.ThrowsAny<Exception>(() => Managed(() => { action(); return 0; }));
            Assert.Equal((Array.IndexOf(cases, action), platform.GetType()), (Array.IndexOf(cases, action), managed.GetType()));
        }

        Assert.ThrowsAny<ArgumentException>(() => Managed(() => DocumentCrypto.AesCbcEncrypt(key, new byte[8], new byte[16], pkcs7: false)));
    }

    [Fact]
    public void The_managed_scope_ends_with_its_disposal_and_does_not_reach_other_flows()
    {
        Assert.False(DocumentCrypto.UsesManaged);
        using (DocumentCrypto.UseManaged())
        {
            using (DocumentCrypto.UseManaged())
            {
                Assert.True(DocumentCrypto.UsesManaged);
            }

            Assert.True(DocumentCrypto.UsesManaged);
            var seenElsewhere = true;
            var other = new Thread(() => seenElsewhere = DocumentCrypto.UsesManaged);
            using (ExecutionContext.SuppressFlow())
            {
                other.Start();
            }

            other.Join();
            Assert.False(seenElsewhere);
        }

        Assert.False(DocumentCrypto.UsesManaged);
    }
}
