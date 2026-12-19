// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The AES block cipher (FIPS-197) with 128, 192 and 256-bit keys, written for platforms whose base library refuses
/// AES (the browser), with the ECB and CBC modes of NIST SP 800-38A and the PKCS#7 padding (RFC 5652 §6.3).
/// Decryption uses the equivalent inverse cipher of FIPS-197 §5.3.5 (InvMixColumns applied to the round keys).
/// <para>
/// Limitation: the rounds read lookup tables at indexes that depend on the key and the data, so the time taken can
/// leak through a shared processor cache. That is acceptable here, where a document is encrypted or decrypted on the
/// user's own device with keys the user already holds; it is not a cipher for a server exposed to attackers who can
/// time it.
/// </para>
/// </summary>
internal sealed class ManagedAes
{
    private const int BlockSize = 16;

    private readonly uint[] _encryptKeys;
    private readonly uint[] _decryptKeys;
    private readonly int _rounds;

    /// <summary>Expands a 16, 24 or 32-byte key; any other size throws <see cref="CryptographicException"/>.</summary>
    public ManagedAes(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length is not (16 or 24 or 32))
        {
            throw new CryptographicException("Specified key is not a valid size for this algorithm.");
        }

        _rounds = (key.Length / 4) + 6;
        _encryptKeys = ExpandKey(key, _rounds);
        _decryptKeys = InverseKeys(_encryptKeys, _rounds);
    }

    public byte[] EncryptEcb(ReadOnlySpan<byte> data)
    {
        var output = new byte[WholeBlocks(data.Length, encrypting: true)];
        for (var offset = 0; offset < output.Length; offset += BlockSize)
        {
            EncryptBlock(data.Slice(offset, BlockSize), output.AsSpan(offset, BlockSize));
        }

        return output;
    }

    public byte[] DecryptEcb(ReadOnlySpan<byte> data)
    {
        var output = new byte[WholeBlocks(data.Length, encrypting: false)];
        for (var offset = 0; offset < output.Length; offset += BlockSize)
        {
            DecryptBlock(data.Slice(offset, BlockSize), output.AsSpan(offset, BlockSize));
        }

        return output;
    }

    /// <summary>CBC encryption (SP 800-38A §6.2): each plaintext block is XORed with the previous ciphertext block
    /// (the initialisation vector for the first) before it is encrypted.</summary>
    public byte[] EncryptCbc(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7)
    {
        CheckIv(iv);
        ReadOnlySpan<byte> input = pkcs7 ? Pad(data) : data;
        var output = new byte[WholeBlocks(input.Length, encrypting: true)];
        Span<byte> block = stackalloc byte[BlockSize];
        ReadOnlySpan<byte> previous = iv;
        for (var offset = 0; offset < output.Length; offset += BlockSize)
        {
            Xor(input.Slice(offset, BlockSize), previous, block);
            EncryptBlock(block, output.AsSpan(offset, BlockSize));
            previous = output.AsSpan(offset, BlockSize);
        }

        return output;
    }

    /// <summary>CBC decryption; with <paramref name="pkcs7"/>, a padding that is not 1 to 16 bytes all equal to its
    /// length throws <see cref="CryptographicException"/>.</summary>
    public byte[] DecryptCbc(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pkcs7)
    {
        CheckIv(iv);
        var output = new byte[WholeBlocks(data.Length, encrypting: false)];
        Span<byte> block = stackalloc byte[BlockSize];
        ReadOnlySpan<byte> previous = iv;
        for (var offset = 0; offset < output.Length; offset += BlockSize)
        {
            DecryptBlock(data.Slice(offset, BlockSize), block);
            Xor(block, previous, output.AsSpan(offset, BlockSize));
            previous = data.Slice(offset, BlockSize);
        }

        return pkcs7 ? Unpad(output) : output;
    }

    private void EncryptBlock(ReadOnlySpan<byte> input, Span<byte> output) =>
        Transform(input, output, _encryptKeys, AesTables.Encrypt, AesTables.SBox, 1);

    private void DecryptBlock(ReadOnlySpan<byte> input, Span<byte> output) =>
        Transform(input, output, _decryptKeys, AesTables.Decrypt, AesTables.InverseSBox, 3);

    // One block through every round, on four big-endian columns. The column i of a round reads the row r byte of the
    // column i + r * step: step 1 is ShiftRows (encryption), step 3 (that is, -1 modulo 4) InvShiftRows (decryption).
    private void Transform(ReadOnlySpan<byte> input, Span<byte> output, uint[] keys, uint[] table, byte[] box, int step)
    {
        Span<uint> state = stackalloc uint[4];
        Span<uint> next = stackalloc uint[4];
        for (var i = 0; i < 4; i++)
        {
            state[i] = BinaryPrimitives.ReadUInt32BigEndian(input[(i * 4)..]) ^ keys[i];
        }

        for (var round = 1; round < _rounds; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                next[i] = Column(table, state[i], state[(i + step) & 3], state[(i + (2 * step)) & 3], state[(i + (3 * step)) & 3]) ^ keys[(round * 4) + i];
            }

            next.CopyTo(state);
        }

        for (var i = 0; i < 4; i++)
        {
            var last = Substitute(box, state[i], state[(i + step) & 3], state[(i + (2 * step)) & 3], state[(i + (3 * step)) & 3]);
            BinaryPrimitives.WriteUInt32BigEndian(output[(i * 4)..], last ^ keys[(_rounds * 4) + i]);
        }
    }

    // SubBytes, ShiftRows and MixColumns of one output column: row 0 of a, row 1 of b, row 2 of c, row 3 of d; the
    // table holds the row 0 column and the other rows are its rotations.
    private static uint Column(uint[] table, uint a, uint b, uint c, uint d) =>
        table[a >> 24]
        ^ BitOperations.RotateRight(table[(byte)(b >> 16)], 8)
        ^ BitOperations.RotateRight(table[(byte)(c >> 8)], 16)
        ^ BitOperations.RotateRight(table[(byte)d], 24);

    // The last round, without MixColumns.
    private static uint Substitute(byte[] box, uint a, uint b, uint c, uint d) =>
        ((uint)box[a >> 24] << 24) | ((uint)box[(byte)(b >> 16)] << 16) | ((uint)box[(byte)(c >> 8)] << 8) | box[(byte)d];

    // KeyExpansion, FIPS-197 §5.2.
    private static uint[] ExpandKey(byte[] key, int rounds)
    {
        var length = key.Length / 4;
        var words = new uint[4 * (rounds + 1)];
        for (var i = 0; i < length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(i * 4));
        }

        byte rcon = 1;
        for (var i = length; i < words.Length; i++)
        {
            var temp = words[i - 1];
            if (i % length == 0)
            {
                temp = SubWord(BitOperations.RotateLeft(temp, 8)) ^ ((uint)rcon << 24);
                rcon = AesTables.Times2(rcon);
            }
            else if (length > 6 && i % length == 4)
            {
                temp = SubWord(temp);
            }

            words[i] = words[i - length] ^ temp;
        }

        return words;
    }

    private static uint SubWord(uint word) => Substitute(AesTables.SBox, word, word, word, word);

    // The round keys of the equivalent inverse cipher: in reverse order, InvMixColumns applied to all but the first
    // and the last. InvMixColumns of a word is the decryption table at the S-box of each byte, as S and I cancel.
    private static uint[] InverseKeys(uint[] keys, int rounds)
    {
        var inverse = new uint[keys.Length];
        for (var round = 0; round <= rounds; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                var word = keys[((rounds - round) * 4) + i];
                inverse[(round * 4) + i] = round == 0 || round == rounds ? word : InverseMixColumn(word);
            }
        }

        return inverse;
    }

    private static uint InverseMixColumn(uint word)
    {
        var box = AesTables.SBox;
        return Column(AesTables.Decrypt, (uint)box[word >> 24] << 24, (uint)box[(byte)(word >> 16)] << 16, (uint)box[(byte)(word >> 8)] << 8, box[(byte)word]);
    }

    private static void Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> output)
    {
        for (var i = 0; i < BlockSize; i++)
        {
            output[i] = (byte)(a[i] ^ b[i]);
        }
    }

    // As the platform: a partial block to encrypt is a wrong argument, a partial block to decrypt is a bad ciphertext.
    private static int WholeBlocks(int length, bool encrypting) => length % BlockSize == 0
        ? length
        : throw (encrypting
            ? new ArgumentException("The input data is not a complete block.", "plaintext")
            : new CryptographicException("The input data is not a complete block."));

    private static void CheckIv(ReadOnlySpan<byte> iv)
    {
        if (iv.Length != BlockSize)
        {
            throw new ArgumentException("Specified initial vector (IV) does not match the block size for this algorithm.", nameof(iv));
        }
    }

    // PKCS#7: 1 to 16 bytes, each holding the count, always added (a full block when the data is already aligned).
    private static byte[] Pad(ReadOnlySpan<byte> data)
    {
        var count = BlockSize - (data.Length % BlockSize);
        var padded = new byte[data.Length + count];
        data.CopyTo(padded);
        padded.AsSpan(data.Length).Fill((byte)count);
        return padded;
    }

    private static byte[] Unpad(byte[] data)
    {
        var count = data.Length == 0 ? 0 : data[^1];
        if (count is < 1 or > BlockSize || data.AsSpan(data.Length - count).ContainsAnyExcept((byte)count))
        {
            throw new CryptographicException("Padding is invalid and cannot be removed.");
        }

        return data[..^count];
    }
}
