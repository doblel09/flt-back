using System.Text;
using Flt.Domain.Files;

namespace Flt.UnitTests.Files;

/// <summary>TIE-03 (026): el comprobante acepta un PDF reconocido por su contenido y nada más.</summary>
public class ProofFileRulesTests
{
    private static bool IsPdf(byte[] content)
        => PdfSniffer.IsPdf(content.AsSpan(0, Math.Min(16, content.Length)), content.AsSpan(Math.Max(0, content.Length - PdfSniffer.TailBytes)));

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    [Theory]
    [InlineData("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF")]
    [InlineData("%PDF-1.7\nx\n%%EOF\n")]
    [InlineData("%PDF-1.7\nx\n%%EOF\r\n\r\n  ")]
    public void A_pdf_starts_with_its_signature_and_ends_with_EOF(string text) => Assert.True(IsPdf(Bytes(text)));

    [Theory]
    [InlineData("")]
    [InlineData("%PDF-1.4")]
    [InlineData("%PDF-1.4\nsin final")]
    [InlineData("PDF-1.4\n%%EOF")]
    [InlineData("hola, soy un texto\n%%EOF")]
    [InlineData("%%EOF")]
    public void Anything_else_is_not_a_pdf(string text) => Assert.False(IsPdf(Bytes(text)));

    [Fact]
    public void An_executable_and_an_image_are_not_a_pdf()
    {
        Assert.False(IsPdf([.. "MZ"u8.ToArray(), 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0]));
        Assert.False(IsPdf([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]));
    }

    [Theory]
    [InlineData("/JavaScript")]
    [InlineData("/JS")]
    [InlineData("/OpenAction")]
    [InlineData("/AA")]
    [InlineData("/Launch")]
    [InlineData("/EmbeddedFile")]
    [InlineData("/RichMedia")]
    [InlineData("/SubmitForm")]
    [InlineData("/J#61vaScript")]
    [InlineData("/#4AavaScript")]
    public void A_pdf_with_active_content_is_detected_even_with_escaped_names(string name)
        => Assert.True(PdfSniffer.HasActiveContent(Bytes($"%PDF-1.4\n1 0 obj<</S {name} (x)>>endobj\n%%EOF")));

    [Fact]
    public void A_plain_pdf_has_no_active_content()
        => Assert.False(PdfSniffer.HasActiveContent(Bytes("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R/Length 12>>endobj\n/JSX /AAA\n%%EOF")));

    [Fact]
    public void The_end_marker_is_looked_for_in_the_last_kilobyte_only()
    {
        var farFromTheEnd = Bytes("%PDF-1.4\n%%EOF\n" + new string('x', 2000));

        Assert.False(IsPdf(farFromTheEnd));
    }

    [Fact]
    public void Only_a_payment_proof_can_be_a_pdf_and_it_is_private()
    {
        var proof = StoredFile.CreatePdf(FilePurpose.PaymentProof, @"C:\Users\ana\recibo.pdf", 1200, DateTime.UtcNow);

        Assert.Equal(("application/pdf", "recibo.pdf", true), (proof.ContentType, proof.FileName, proof.IsPrivate));
        Assert.StartsWith("payment-proofs/", proof.Key);
        Assert.EndsWith(".pdf", proof.Key);
        Assert.Throws<ArgumentException>(() => StoredFile.CreatePdf(FilePurpose.CustomerPhoto, "x.pdf", 10, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => StoredFile.CreatePdf(FilePurpose.ProductPhoto, "x.pdf", 10, DateTime.UtcNow));
    }

    [Fact]
    public void An_image_proof_keeps_its_format_and_the_product_photo_stays_public()
    {
        var image = StoredFile.Create(FilePurpose.PaymentProof, "t.png", ImageFormat.Png, 50, DateTime.UtcNow);
        var product = StoredFile.Create(FilePurpose.ProductPhoto, "p.jpg", ImageFormat.Jpeg, 50, DateTime.UtcNow);

        Assert.Equal(("image/png", true, false), (image.ContentType, image.IsPrivate, product.IsPrivate));
        Assert.Equal(10L * 1024 * 1024, FileRules.MaxProofBytes);
    }
}
