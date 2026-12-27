using System.Globalization;
using System.Text;

namespace Flt.Infrastructure.Invoices;

/// <summary>
/// Un escritor mínimo de PDF, sin paquetes: páginas A4, texto en Helvetica (normal y negrita, codificación WinAnsi), líneas y rectángulos.
/// Las coordenadas se miden en puntos desde la esquina superior izquierda. El texto va sin comprimir.
/// </summary>
internal sealed class PdfWriter
{
    public const double PageWidth = 595;
    public const double PageHeight = 842;

    private readonly List<PdfPage> _pages = [];

    public PdfPage AddPage()
    {
        var page = new PdfPage();
        _pages.Add(page);
        return page;
    }

    public byte[] ToBytes()
    {
        if (_pages.Count == 0) AddPage();

        using var stream = new MemoryStream();
        var offsets = new List<long>();

        void Write(string text) => stream.Write(Encoding.Latin1.GetBytes(text));
        void Begin(int number)
        {
            offsets.Add(stream.Position);
            Write($"{number} 0 obj\n");
        }

        Write("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        // 1 catálogo, 2 páginas, 3 y 4 las fuentes; después, por página: la página y su contenido.
        Begin(1);
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        Write($"<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select((_, i) => $"{5 + i * 2} 0 R"))}] >>\nendobj\n");
        Begin(3);
        Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");
        Begin(4);
        Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");
        for (var i = 0; i < _pages.Count; i++)
        {
            var content = Encoding.Latin1.GetBytes(_pages[i].Content());
            Begin(5 + i * 2);
            Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(PageWidth)} {Num(PageHeight)}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + i * 2} 0 R >>\nendobj\n");
            Begin(6 + i * 2);
            Write($"<< /Length {content.Length} >>\nstream\n");
            stream.Write(content);
            Write("\nendstream\nendobj\n");
        }

        var xref = stream.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return stream.ToArray();
    }

    internal static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

internal sealed class PdfPage
{
    private readonly StringBuilder _content = new();

    public string Content() => _content.ToString();

    /// <summary>Escribe una línea de texto. <paramref name="x"/> es el borde izquierdo, o el derecho si <paramref name="alignRight"/>.</summary>
    public void Text(double x, double top, string text, double size, bool bold = false, string color = "0.02 0.08 0.24", bool alignRight = false)
    {
        var left = alignRight ? x - Helvetica.Width(text, size, bold) : x;
        _content.Append($"BT /{(bold ? "F2" : "F1")} {PdfWriter.Num(size)} Tf {color} rg 1 0 0 1 {PdfWriter.Num(left)} {PdfWriter.Num(PdfWriter.PageHeight - top - size)} Tm ({Escape(text)}) Tj ET\n");
    }

    public void Line(double x1, double top1, double x2, double top2, string color = "0.84 0.86 0.92", double width = 0.75)
        => _content.Append($"{PdfWriter.Num(width)} w {color} RG {PdfWriter.Num(x1)} {PdfWriter.Num(PdfWriter.PageHeight - top1)} m {PdfWriter.Num(x2)} {PdfWriter.Num(PdfWriter.PageHeight - top2)} l S\n");

    public void Rect(double x, double top, double width, double height, string fillColor)
        => _content.Append($"{fillColor} rg {PdfWriter.Num(x)} {PdfWriter.Num(PdfWriter.PageHeight - top - height)} {PdfWriter.Num(width)} {PdfWriter.Num(height)} re f\n");

    /// <summary>Lo que cabe en un string de PDF con WinAnsi: Latin-1 para el español; lo demás se vuelve «?».</summary>
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '(' or ')') builder.Append('\\').Append(c);
            else if (c < 32) builder.Append(' ');
            else builder.Append(c <= 255 ? c : '?');
        }

        return builder.ToString();
    }
}

/// <summary>Anchos de Helvetica (por 1000 unidades), para alinear a la derecha y partir líneas largas.</summary>
internal static class Helvetica
{
    private static readonly int[] Widths =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, // ␣ ! " # $ % & ' ( ) * + , - . /
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556, // 0-9 : ; < = > ?
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, // @ A-O
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, // P-Z [ \ ] ^ _
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, // ` a-o
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,       // p-z { | } ~
    ];

    public static double Width(string text, double size, bool bold)
    {
        double total = 0;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            total += c is >= ' ' and <= '~' ? Widths[c - ' '] : 556;
        }

        return total * size / 1000 * (bold ? 1.06 : 1);
    }

    /// <summary>Parte el texto en líneas que caben en <paramref name="maxWidth"/> puntos.</summary>
    public static IReadOnlyList<string> Wrap(string text, double size, bool bold, double maxWidth)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && Width(candidate, size, bold) > maxWidth)
            {
                lines.Add(current);
                current = word;
            }
            else
                current = candidate;
        }

        if (current.Length > 0) lines.Add(current);
        return lines.Count == 0 ? [""] : lines;
    }
}
