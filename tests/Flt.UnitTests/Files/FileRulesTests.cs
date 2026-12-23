using Flt.Domain.Files;

namespace Flt.UnitTests.Files;

public class FileRulesTests
{
    [Fact]
    public void IMG_02_the_format_comes_from_the_first_bytes()
    {
        Assert.Equal(ImageFormat.Jpeg, ImageFormatSniffer.Detect([0xFF, 0xD8, 0xFF, 0xE0, 0, 0]));
        Assert.Equal(ImageFormat.Png, ImageFormatSniffer.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]));
        Assert.Equal(ImageFormat.WebP, ImageFormatSniffer.Detect("RIFF\0\0\0\0WEBPVP8 "u8));
    }

    [Fact]
    public void ARC_04_a_pdf_a_program_or_text_are_not_images_whatever_they_are_called()
    {
        Assert.Null(ImageFormatSniffer.Detect("%PDF-1.7\n"u8));
        Assert.Null(ImageFormatSniffer.Detect([0x4D, 0x5A, 0x90, 0x00, 0x03, 0, 0, 0, 0, 0, 0, 0])); // MZ: ejecutable de Windows
        Assert.Null(ImageFormatSniffer.Detect("hola, soy una foto"u8));
        Assert.Null(ImageFormatSniffer.Detect([]));
        Assert.Null(ImageFormatSniffer.Detect([0xFF, 0xD8]));
        Assert.Null(ImageFormatSniffer.Detect("RIFF\0\0\0\0WAVEfmt "u8)); // RIFF, pero de audio
    }

    [Fact]
    public void Heic_is_recognized_so_it_can_be_explained()
    {
        Assert.True(ImageFormatSniffer.IsHeic([0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c']));
        Assert.True(ImageFormatSniffer.IsHeic([0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'i', (byte)'f', (byte)'1']));
        Assert.False(ImageFormatSniffer.IsHeic("%PDF-1.7\n\n\n\n"u8));
        Assert.False(ImageFormatSniffer.IsHeic([]));
    }

    [Fact]
    public void The_limits_are_the_ones_in_the_requirement()
    {
        Assert.Equal(10 * 1024 * 1024, FileRules.MaxImageBytes);
        Assert.Equal(12 * 1024 * 1024, FileRules.MaxRequestBytes);
        Assert.Equal(50_000_000, FileRules.MaxPixels);
        Assert.Equal(TimeSpan.FromHours(24), FileRules.OrphanLifetime);
    }

    [Theory]
    [InlineData("foto.png", "foto.png")]
    [InlineData(@"C:\Users\ana\Fotos\puerta.jpg", "puerta.jpg")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("  con espacios.jpg  ", "con espacios.jpg")]
    [InlineData(null, "")]
    public void The_client_file_name_loses_its_folders(string? name, string expected) => Assert.Equal(expected, FileRules.CleanName(name));

    [Fact]
    public void A_very_long_name_is_cut_and_control_characters_are_dropped()
    {
        Assert.Equal(FileRules.MaxFileNameLength, FileRules.CleanName(new string('a', 500) + ".jpg").Length);
        Assert.Equal("ab.jpg", FileRules.CleanName("a\r\nb.jpg"));
    }

    [Fact]
    public void ARC_01_the_object_key_is_made_by_the_server_never_from_the_client_name()
    {
        var now = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var file = StoredFile.Create(FilePurpose.CustomerPhoto, "../../evil.png", ImageFormat.Png, 1234, now);

        Assert.Equal($"customer-photos/{file.Id:N}.png", file.Key);
        Assert.DoesNotContain("evil", file.Key);
        Assert.Equal("image/png", file.ContentType);
        Assert.True(file.IsPrivate);
        Assert.False(StoredFile.Create(FilePurpose.ProductPhoto, "x.jpg", ImageFormat.Jpeg, 1, now).IsPrivate);
    }

    [Fact]
    public void IMG_05_only_a_file_without_owner_and_24_hours_old_is_an_orphan()
    {
        var created = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var file = StoredFile.Create(FilePurpose.CustomerPhoto, "x.jpg", ImageFormat.Jpeg, 1, created);

        Assert.False(file.IsOrphanedAt(created.AddHours(23).AddMinutes(59)));
        Assert.True(file.IsOrphanedAt(created.AddHours(24)));

        file.LinkTo("Order", Guid.NewGuid());
        Assert.False(file.IsOrphanedAt(created.AddDays(30)));
    }
}
