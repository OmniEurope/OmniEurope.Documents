// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal.Crypto;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;
using LyraEuropa.Documents.Pdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>
/// PDF encryption and decryption through the managed hashes, AES and NFKC that run in the browser, forced on the
/// desktop by <see cref="DocumentCrypto.UseManaged"/>: the editor encrypts a multi-page document that opens again
/// with either non-ASCII password, a file encrypted by one path opens through the other, the encryption dictionary
/// is the same bytes both ways, and every cipher of the standard security handler (RC4 40 and 128 bits, AES-128,
/// AES-256 revisions 5 and 6) opens through the managed path.
/// </summary>
public sealed class PdfManagedCryptoTests
{
    private const string UserPassword = "été-ﬁ①";
    private const string OwnerPassword = "propriétaire Ⅸ ＡＢＣ";

    private static readonly string[] PageTexts = ["First page figures", "Second page notes", "Third page summary"];

    private static PdfDocument Source()
    {
        var builder = new PdfDocumentBuilder { Title = "Quarterly" };
        foreach (var text in PageTexts)
        {
            builder.AddPage().DrawText(text, 50, 700, PdfFont.Sans, 12);
        }

        return PdfDocument.Open(builder.ToArray());
    }

    private static byte[] Encrypt(PdfDocument source) =>
        PdfEditor.Encrypt(source, new PdfEncryption(UserPassword, OwnerPassword) { Permissions = PdfPermissions.Print });

    private static T Managed<T>(Func<T> action)
    {
        using var scope = DocumentCrypto.UseManaged();
        return action();
    }

    private static void AssertOpens(byte[] data, string password, bool owner)
    {
        var document = PdfDocument.Open(data, password);

        Assert.Equal(PageTexts.Length, document.PageCount);
        Assert.Equal("Quarterly", document.Information.Title);
        Assert.Equal(PageTexts, Enumerable.Range(1, document.PageCount).Select(number => document.GetPage(number).Text.Trim()));
        Assert.Equal((PdfPermissions.Print, owner), (document.Permissions, document.OpenedAsOwner));
    }

    [Fact]
    public void The_editor_encrypts_through_the_managed_path_and_both_passwords_open_it()
    {
        using var scope = DocumentCrypto.UseManaged();
        var data = Encrypt(Source());

        AssertOpens(data, UserPassword, owner: false);
        AssertOpens(data, OwnerPassword, owner: true);
        Assert.Throws<LyraEuropa.Documents.Pdf.Reading.PdfPasswordException>(() => PdfDocument.Open(data, "été-fi1x"));
    }

    [Fact]
    public void A_file_encrypted_by_one_path_opens_through_the_other()
    {
        var byPlatform = Encrypt(Source());
        var byManaged = Managed(() => Encrypt(Source()));

        foreach (var (password, owner) in new[] { (UserPassword, false), (OwnerPassword, true) })
        {
            Managed(() => { AssertOpens(byPlatform, password, owner); return 0; });
            AssertOpens(byManaged, password, owner);
        }
    }

    [Fact]
    public void The_encryption_dictionary_is_the_same_bytes_both_ways()
    {
        var fileKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var userSalts = Enumerable.Range(0xA0, 16).Select(i => (byte)i).ToArray();
        var ownerSalts = Enumerable.Range(0xB0, 16).Select(i => (byte)i).ToArray();
        byte[] permsTail = [0xC0, 0xC1, 0xC2, 0xC3];
        var encryption = new PdfEncryption(UserPassword, OwnerPassword) { Permissions = PdfPermissions.Print | PdfPermissions.Copy };
        string[] Entries(PdfDictionary dictionary) =>
            [.. new[] { "O", "U", "OE", "UE", "Perms" }.Select(key => Convert.ToHexString(((PdfString)dictionary[key]!).Bytes))];

        var platform = Entries(PdfEncryptor.Create(encryption, fileKey, userSalts, ownerSalts, permsTail).Dictionary);
        var managed = Managed(() => Entries(PdfEncryptor.Create(encryption, fileKey, userSalts, ownerSalts, permsTail).Dictionary));

        Assert.Equal(platform, managed);
    }

    [Theory]
    [InlineData(PdfCipher.Rc4Bits40, "user")]
    [InlineData(PdfCipher.Rc4Bits40, "owner")]
    [InlineData(PdfCipher.Rc4Bits128, "user")]
    [InlineData(PdfCipher.Rc4Bits128, "owner")]
    [InlineData(PdfCipher.Aes128, "user")]
    [InlineData(PdfCipher.Aes128, "owner")]
    [InlineData(PdfCipher.Aes128ClearStrings, "user")]
    [InlineData(PdfCipher.Aes256, "user")]
    [InlineData(PdfCipher.Aes256, "owner")]
    [InlineData(PdfCipher.Aes256Revision5, "user")]
    [InlineData(PdfCipher.Aes256Revision5, "owner")]
    public void Every_standard_cipher_opens_through_the_managed_path(PdfCipher cipher, string password)
    {
        var data = EncryptedPdf.Create(cipher, "user", "owner");
        using var scope = DocumentCrypto.UseManaged();

        var document = PdfDocument.Open(data, password);

        Assert.Equal((EncryptedPdf.Title, "Secret"), (document.Information.Title, document.GetPage(1).Text));
        Assert.Equal(password == "owner", document.OpenedAsOwner);
    }
}
