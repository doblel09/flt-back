using Flt.Application.Emails;
using Flt.Emails.Templates;

namespace Flt.Emails;

/// <summary>La versión de solo texto de cada correo (COR-03). Sigue docs/diseno/html/correo-solo-texto.html. Nada se escapa: es texto plano.</summary>
internal static class EmailText
{
    public static string CreatePassword(CreatePasswordModel model) => Compose(
        EmailContent.CreatePasswordSubject,
        EmailContent.Greeting(model.Name),
        "Recibimos una solicitud para cambiar la\ncontraseña de tu cuenta en el panel.",
        $"{EmailContent.CreatePasswordButton}:\n{model.Link}",
        EmailContent.CreatePasswordValidity(model.ValidFor),
        "Si no lo pediste, ignora este correo. Tu\ncontraseña no cambiará.");

    public static string PasswordChanged(PasswordChangedModel model) => Compose(
        EmailContent.PasswordChangedSubject,
        EmailContent.Greeting(model.Name),
        EmailContent.PasswordChangedWhen(model.ChangedAt),
        EmailContent.PasswordChangedSessions,
        EmailContent.PasswordChangedWasNotYouQuestion + EmailContent.PasswordChangedWasNotYouAnswer);

    private static string Compose(string title, params string[] paragraphs)
    {
        var parts = new List<string> { "FLT TECHNOLOGIES", title };
        parts.AddRange(paragraphs.Where(p => p.Length > 0));
        parts.Add($"--\n{EmailContent.FooterLine1}\n{EmailContent.FooterLine2}");
        return string.Join("\n\n", parts) + "\n";
    }
}
