// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Internal.Crypto;

namespace LyraEuropa.Documents.Tests.Internal.Crypto;

/// <summary>
/// The managed hashes and AES against published known answers: FIPS-197 appendices B and C (one AES block with
/// 128, 192 and 256-bit keys), NIST SP 800-38A appendix F (ECB and CBC, four blocks), the RFC 1321 §A.5 test suite
/// for MD5 and the FIPS 180 examples for SHA-256, SHA-384 and SHA-512 (the empty message, "abc", the two-block
/// messages and one million 'a').
/// </summary>
public sealed class CryptoKnownAnswerTests
{
    private const string Fips197Plain = "00112233445566778899AABBCCDDEEFF";
    private const string Sp80038APlain =
        "6BC1BEE22E409F96E93D7E117393172AAE2D8A571E03AC9C9EB76FAC45AF8E5130C81C46A35CE411E5FBC1191A0A52EFF69F2445DF4F9B17AD2B417BE66C3710";
    private const string Sp80038AIv = "000102030405060708090A0B0C0D0E0F";
    private const string Aes128Bytes = "2B7E151628AED2A6ABF7158809CF4F3C";
    private const string Aes192Bytes = "8E73B0F7DA0E6452C810F32B809079E562F8EAD2522C6B7B";
    private const string Aes256Bytes = "603DEB1015CA71BE2B73AEF0857D77811F352C073B6108D72D9810A30914DFF4";
    private const string Sha256TwoBlocks = "abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq";
    private const string Sha512TwoBlocks =
        "abcdefghbcdefghicdefghijdefghijkefghijklfghijklmghijklmnhijklmnoijklmnopjklmnopqklmnopqrlmnopqrsmnopqrstnopqrstu";

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    [Theory]
    [InlineData("000102030405060708090A0B0C0D0E0F", Fips197Plain, "69C4E0D86A7B0430D8CDB78070B4C55A")]
    [InlineData("000102030405060708090A0B0C0D0E0F1011121314151617", Fips197Plain, "DDA97CA4864CDFE06EAF70A0EC0D7191")]
    [InlineData("000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F", Fips197Plain, "8EA2B7CA516745BFEAFC49904B496089")]
    [InlineData(Aes128Bytes, "3243F6A8885A308D313198A2E0370734", "3925841D02DC09FBDC118597196A0B32")]
    public void Aes_blocks_match_fips_197(string key, string plain, string cipher)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(cipher, Convert.ToHexString(DocumentCrypto.AesEcbEncrypt(Hex(key), Hex(plain))));
        Assert.Equal(plain, Convert.ToHexString(DocumentCrypto.AesEcbDecrypt(Hex(key), Hex(cipher))));
    }

    [Theory]
    [InlineData(Aes128Bytes, "3AD77BB40D7A3660A89ECAF32466EF97F5D3D58503B9699DE785895A96FDBAAF43B1CD7F598ECE23881B00E3ED0306887B0C785E27E8AD3F8223207104725DD4")]
    [InlineData(Aes192Bytes, "BD334F1D6E45F25FF712A214571FA5CC974104846D0AD3AD7734ECB3ECEE4EEFEF7AFD2270E2E60ADCE0BA2FACE6444E9A4B41BA738D6C72FB16691603C18E0E")]
    [InlineData(Aes256Bytes, "F3EED1BDB5D2A03C064B5A7E3DB181F8591CCB10D410ED26DC5BA74A31362870B6ED21B99CA6F4F9F153E7B1BEAFED1D23304B7A39F9F3FF067D8D8F9E24ECC7")]
    public void Ecb_matches_sp_800_38a(string key, string cipher)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(cipher, Convert.ToHexString(DocumentCrypto.AesEcbEncrypt(Hex(key), Hex(Sp80038APlain))));
        Assert.Equal(Sp80038APlain, Convert.ToHexString(DocumentCrypto.AesEcbDecrypt(Hex(key), Hex(cipher))));
    }

    [Theory]
    [InlineData(Aes128Bytes, "7649ABAC8119B246CEE98E9B12E9197D5086CB9B507219EE95DB113A917678B273BED6B8E3C1743B7116E69E222295163FF1CAA1681FAC09120ECA307586E1A7")]
    [InlineData(Aes192Bytes, "4F021DB243BC633D7178183A9FA071E8B4D9ADA9AD7DEDF4E5E738763F69145A571B242012FB7AE07FA9BAAC3DF102E008B0E27988598881D920A9E64F5615CD")]
    [InlineData(Aes256Bytes, "F58C4C04D6E5F1BA779EABFB5F7BFBD69CFC4E967EDB808D679F777BC6702C7D39F23369A9D9BACFA530E26304231461B2EB05E2C39BE9FCDA6C19078C6A9D1B")]
    public void Cbc_matches_sp_800_38a(string key, string cipher)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(cipher, Convert.ToHexString(DocumentCrypto.AesCbcEncrypt(Hex(key), Hex(Sp80038AIv), Hex(Sp80038APlain), pkcs7: false)));
        Assert.Equal(Sp80038APlain, Convert.ToHexString(DocumentCrypto.AesCbcDecrypt(Hex(key), Hex(Sp80038AIv), Hex(cipher), pkcs7: false)));
    }

    [Fact]
    public void Pkcs7_padding_adds_a_whole_block_to_aligned_data_and_is_removed_on_decryption()
    {
        using var managed = DocumentCrypto.UseManaged();
        var key = Hex(Aes128Bytes);
        var iv = Hex(Sp80038AIv);
        var aligned = Hex(Sp80038APlain)[..16];

        var cipher = DocumentCrypto.AesCbcEncrypt(key, iv, aligned, pkcs7: true);

        Assert.Equal(32, cipher.Length);
        Assert.Equal("7649ABAC8119B246CEE98E9B12E9197D", Convert.ToHexString(cipher[..16]));
        Assert.Equal(aligned, DocumentCrypto.AesCbcDecrypt(key, iv, cipher, pkcs7: true));
        Assert.Equal([.. aligned, .. Enumerable.Repeat((byte)16, 16)], DocumentCrypto.AesCbcDecrypt(key, iv, cipher, pkcs7: false));
    }

    [Theory]
    [InlineData("", "D41D8CD98F00B204E9800998ECF8427E")]
    [InlineData("a", "0CC175B9C0F1B6A831C399E269772661")]
    [InlineData("abc", "900150983CD24FB0D6963F7D28E17F72")]
    [InlineData("message digest", "F96B697D7CB7938D525A2F31AAF161D0")]
    [InlineData("abcdefghijklmnopqrstuvwxyz", "C3FCD3D76192E4007DFB496CCA67E13B")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789", "D174AB98D277D9F5A5611C2C9F419D9F")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345678901234567890", "57EDF4A22BE3C955AC49DA2E2107B67A")]
    public void Md5_matches_the_rfc_1321_suite(string message, string digest)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(digest, Convert.ToHexString(DocumentCrypto.Md5(Ascii(message))));
    }

    [Theory]
    [InlineData("", "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855")]
    [InlineData("abc", "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    [InlineData(Sha256TwoBlocks, "248D6A61D20638B8E5C026930C3E6039A33CE45964FF2167F6ECEDD419DB06C1")]
    public void Sha256_matches_fips_180(string message, string digest)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(digest, Convert.ToHexString(DocumentCrypto.Sha256(Ascii(message))));
    }

    [Theory]
    [InlineData("", "38B060A751AC96384CD9327EB1B1E36A21FDB71114BE07434C0CC7BF63F6E1DA274EDEBFE76F65FBD51AD2F14898B95B")]
    [InlineData("abc", "CB00753F45A35E8BB5A03D699AC65007272C32AB0EDED1631A8B605A43FF5BED8086072BA1E7CC2358BAECA134C825A7")]
    [InlineData(Sha512TwoBlocks, "09330C33F71147E83D192FC782CD1B4753111B173B3B05D22FA08086E3B0F712FCC7C71A557E2DB966C3E9FA91746039")]
    public void Sha384_matches_fips_180(string message, string digest)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(digest, Convert.ToHexString(DocumentCrypto.Sha384(Ascii(message))));
    }

    [Theory]
    [InlineData("", "CF83E1357EEFB8BDF1542850D66D8007D620E4050B5715DC83F4A921D36CE9CE47D0D13C5D85F2B0FF8318D2877EEC2F63B931BD47417A81A538327AF927DA3E")]
    [InlineData("abc", "DDAF35A193617ABACC417349AE20413112E6FA4E89A97EA20A9EEEE64B55D39A2192992A274FC1A836BA3C23A3FEEBBD454D4423643CE80E2A9AC94FA54CA49F")]
    [InlineData(Sha512TwoBlocks, "8E959B75DAE313DA8CF4F72814FC143F8F7779C6EB9F7FA17299AEADB6889018501D289E4900F7E4331B99DEC4B5433AC7D329EEB6DD26545E96E55B874BE909")]
    public void Sha512_matches_fips_180(string message, string digest)
    {
        using var managed = DocumentCrypto.UseManaged();

        Assert.Equal(digest, Convert.ToHexString(DocumentCrypto.Sha512(Ascii(message))));
    }

    [Fact]
    public void One_million_a_hashes_to_the_published_digests()
    {
        using var managed = DocumentCrypto.UseManaged();
        var message = Enumerable.Repeat((byte)'a', 1_000_000).ToArray();

        Assert.Equal("CDC76E5C9914FB9281A1C7E284D73E67F1809A48A497200E046D39CCC7112CD0", Convert.ToHexString(DocumentCrypto.Sha256(message)));
        Assert.Equal(
            "9D0E1809716474CB086E834E310A4A1CED149E9C00F248527972CEC5704C2A5B07B8B3DC38ECC4EBAE97DDD87F3D8985",
            Convert.ToHexString(DocumentCrypto.Sha384(message)));
        Assert.Equal(
            "E718483D0CE769644E2E42C7BC15B4638E1F98B13B2044285632A803AFA973EBDE0FF244877EA60A4CB0432CE577C31BEB009C5C2C49AA2E4EADB217AD8CC09B",
            Convert.ToHexString(DocumentCrypto.Sha512(message)));
    }
}
