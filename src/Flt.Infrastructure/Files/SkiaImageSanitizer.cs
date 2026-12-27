using Flt.Application.Files;
using Flt.Domain.Files;
using SkiaSharp;
using DomainFormat = Flt.Domain.Files.ImageFormat;

namespace Flt.Infrastructure.Files;

/// <summary>Abre la imagen, la orienta, la vuelve a crear sin metadatos (GPS incluido) y la guarda en el mismo formato (IMG-04).</summary>
public sealed class SkiaImageSanitizer : IImageSanitizer
{
    public SanitizedImage Sanitize(byte[] original, DomainFormat format)
    {
        try
        {
            using var data = SKData.CreateCopy(original);
            using var codec = SKCodec.Create(data) ?? throw new InvalidImageException(ImageProblem.Unreadable);

            // Los píxeles se revisan con la cabecera, antes de decodificar nada.
            if ((long)codec.Info.Width * codec.Info.Height > FileRules.MaxPixels) throw new InvalidImageException(ImageProblem.TooManyPixels);

            using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidImageException(ImageProblem.Unreadable);
            using var oriented = Orient(decoded, codec.EncodedOrigin);
            using var image = SKImage.FromBitmap(oriented);

            // Al volver a codificar solo viajan los píxeles: el EXIF, el GPS y los demás datos ocultos se quedan atrás.
            using var encoded = format switch
            {
                DomainFormat.Jpeg => image.Encode(SKEncodedImageFormat.Jpeg, 90),
                DomainFormat.Png => image.Encode(SKEncodedImageFormat.Png, 100),
                _ => image.Encode(SKEncodedImageFormat.Webp, 90),
            } ?? throw new InvalidImageException(ImageProblem.Unreadable);

            return new SanitizedImage(encoded.ToArray(), format);
        }
        catch (InvalidImageException)
        {
            throw;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new InvalidImageException(ImageProblem.Unreadable);
        }
    }

    /// <summary>Gira la imagen según la orientación del EXIF, para que se vea derecha sin necesitarlo.</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return source.Copy();

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;
        var result = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        // Cada matriz lleva el punto (x, y) de la foto original al de la imagen de salida, de ancho "width" y alto "height".
        // SKMatrix(scaleX, skewX, transX, skewY, scaleY, transY, 0, 0, 1): x' = scaleX*x + skewX*y + transX; y' = skewY*x + scaleY*y + transY.
        canvas.Concat(origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),           // (w - x, y)
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),  // (w - x, h - y)
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),        // (x, h - y)
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),                 // (y, x)
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, width, 1, 0, 0, 0, 0, 1),           // (w - y, x): 90° horario
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, width, -1, 0, height, 0, 0, 1),  // (w - y, h - x)
            _ => new SKMatrix(0, 1, 0, -1, 0, height, 0, 0, 1),                                 // LeftBottom (y, h - x): 90° antihorario
        });
        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, new SKSamplingOptions(), null);
        return result;
    }
}
