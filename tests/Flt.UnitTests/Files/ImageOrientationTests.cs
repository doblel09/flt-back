using Flt.Domain.Files;
using Flt.Infrastructure.Files;
using SkiaSharp;

namespace Flt.UnitTests.Files;

/// <summary>IMG-06: la foto guardada queda derecha y completa según la orientación EXIF (1 a 8).</summary>
public class ImageOrientationTests
{
    private const int SourceWidth = 48;
    private const int SourceHeight = 32;
    private const int Block = 16;

    private static readonly SKColor TopLeft = new(230, 20, 20);
    private static readonly SKColor TopRight = new(20, 200, 20);
    private static readonly SKColor BottomLeft = new(20, 20, 230);
    private static readonly SKColor BottomRight = new(240, 220, 20);

    // Orientación EXIF -> (ancho, alto) de salida y esquinas (arriba-izq, arriba-der, abajo-izq, abajo-der) como esquinas de la foto original.
    public static TheoryData<int, bool, string> Cases => new()
    {
        { 1, false, "TL TR BL BR" },
        { 2, false, "TR TL BR BL" }, // espejo horizontal
        { 3, false, "BR BL TR TL" }, // 180°
        { 4, false, "BL BR TL TR" }, // espejo vertical
        { 5, true, "TL BL TR BR" },  // transpuesta
        { 6, true, "BL TL BR TR" },  // 90° horario (celular en vertical)
        { 7, true, "BR TR BL TL" },  // transversa
        { 8, true, "TR BR TL BL" },  // 90° antihorario
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void IMG_06_every_exif_orientation_leaves_the_photo_upright(int orientation, bool swapped, string corners)
    {
        var sanitized = new SkiaImageSanitizer().Sanitize(JpegWithOrientation(orientation), ImageFormat.Jpeg);

        using var bitmap = SKBitmap.Decode(sanitized.Content);
        Assert.Equal(swapped ? SourceHeight : SourceWidth, bitmap.Width);
        Assert.Equal(swapped ? SourceWidth : SourceHeight, bitmap.Height);

        var expected = corners.Split(' ').Select(Named).ToArray();
        var found = new[]
        {
            bitmap.GetPixel(Block / 2, Block / 2),
            bitmap.GetPixel(bitmap.Width - Block / 2, Block / 2),
            bitmap.GetPixel(Block / 2, bitmap.Height - Block / 2),
            bitmap.GetPixel(bitmap.Width - Block / 2, bitmap.Height - Block / 2),
        };
        for (var i = 0; i < 4; i++) Assert.True(Close(expected[i], found[i]), $"Orientación {orientation}, esquina {i}: esperado {expected[i]}, hubo {found[i]}.");
    }

    [Fact]
    public void IMG_06_the_sanitized_image_carries_no_orientation_tag()
    {
        var sanitized = new SkiaImageSanitizer().Sanitize(JpegWithOrientation(6), ImageFormat.Jpeg);

        using var codec = SKCodec.Create(new MemoryStream(sanitized.Content))!;
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
        Assert.False(sanitized.Content.AsSpan().IndexOf("Exif"u8) >= 0);
    }

    [Fact]
    public void IMG_06_png_without_orientation_is_not_changed()
    {
        using var source = Source();
        using var image = SKImage.FromBitmap(source);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);

        var sanitized = new SkiaImageSanitizer().Sanitize(png.ToArray(), ImageFormat.Png);

        using var bitmap = SKBitmap.Decode(sanitized.Content);
        Assert.Equal((SourceWidth, SourceHeight), (bitmap.Width, bitmap.Height));
        Assert.Equal(TopLeft, bitmap.GetPixel(Block / 2, Block / 2));
        Assert.Equal(BottomRight, bitmap.GetPixel(SourceWidth - Block / 2, SourceHeight - Block / 2));
    }

    private static SKColor Named(string corner) => corner switch { "TL" => TopLeft, "TR" => TopRight, "BL" => BottomLeft, _ => BottomRight };

    private static bool Close(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) < 50 && Math.Abs(a.Green - b.Green) < 50 && Math.Abs(a.Blue - b.Blue) < 50;

    private static SKBitmap Source()
    {
        var bitmap = new SKBitmap(SourceWidth, SourceHeight);
        bitmap.Erase(new SKColor(128, 128, 128));
        using var canvas = new SKCanvas(bitmap);
        void Fill(int x, int y, SKColor color)
        {
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(x, y, Block, Block, paint);
        }

        Fill(0, 0, TopLeft);
        Fill(SourceWidth - Block, 0, TopRight);
        Fill(0, SourceHeight - Block, BottomLeft);
        Fill(SourceWidth - Block, SourceHeight - Block, BottomRight);
        return bitmap;
    }

    /// <summary>Un JPG de 48×32 con un bloque de color en cada esquina y un APP1 EXIF con solo la orientación.</summary>
    private static byte[] JpegWithOrientation(int orientation)
    {
        using var bitmap = Source();
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = data.ToArray();

        byte[] payload =
        [
            .. "Exif\0\0"u8.ToArray(),
            (byte)'I', (byte)'I', 0x2A, 0, 8, 0, 0, 0, // cabecera TIFF
            1, 0, // una entrada
            0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, // Orientation (SHORT)
            0, 0, 0, 0, // sin más IFD
        ];
        var length = payload.Length + 2;
        byte[] segment = [0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF), .. payload];
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }
}
