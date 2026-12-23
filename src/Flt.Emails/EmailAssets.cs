namespace Flt.Emails;

/// <summary>Imágenes que viajan dentro del correo (no dependen de ningún dominio).</summary>
public static class EmailAssets
{
    /// <summary>Content-ID con el que el HTML apunta al logo: <c>cid:logo-flt</c>.</summary>
    public const string LogoContentId = "logo-flt";

    public static byte[] LogoPng()
    {
        using var stream = typeof(EmailAssets).Assembly.GetManifestResourceStream("Flt.Emails.logo-correo.png")
            ?? throw new InvalidOperationException("Falta el logo del correo dentro de Flt.Emails.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
