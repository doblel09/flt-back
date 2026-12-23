using Flt.Application.Emails;
using Flt.Emails;
using Flt.Infrastructure.Emails;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace Flt.IntegrationTests.Emails;

/// <summary>Se omite si no se pide: manda correos de verdad, así que nunca corre sola ni en el CI.</summary>
public sealed class ManualFactAttribute : FactAttribute
{
    public const string Switch = "EMAIL_PREVIEW_SEND";

    public ManualFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Switch) != "1")
            Skip = $"Prueba manual: define {Switch}=1 (y EMAIL_PREVIEW_TO) para mandar los correos de muestra con el proveedor del .env.";
    }
}

/// <summary>
/// Manda los dos correos con datos de muestra a EMAIL_PREVIEW_TO, con el renderizador y el envío reales, para verlos
/// en una bandeja de verdad. La configuración sale del entorno o, si falta, de flt-back/.env (ignorado por git).
/// Uso: <c>$env:EMAIL_PREVIEW_SEND = "1"; dotnet test Flt.slnx --filter "Category=Manual"</c>
/// </summary>
[Trait("Category", "Manual")]
public class EmailPreviewTests(ITestOutputHelper output)
{
    [ManualFact]
    public async Task Send_both_sample_emails_to_the_preview_address()
    {
        var env = LocalEnvironment.Load();
        var to = env.Get("EMAIL_PREVIEW_TO") ?? throw new InvalidOperationException("Falta EMAIL_PREVIEW_TO (en el entorno o en flt-back/.env).");

        var options = new EmailOptions();
        options.Smtp.Host = env.Get("EMAIL_SMTP_HOST") ?? options.Smtp.Host;
        options.Smtp.Port = int.Parse(env.Get("EMAIL_SMTP_PORT") ?? options.Smtp.Port.ToString());
        options.Smtp.Security = Enum.Parse<SmtpSecurity>(env.Get("EMAIL_SMTP_SECURITY") ?? nameof(SmtpSecurity.None), ignoreCase: true);
        options.Smtp.User = env.Get("EMAIL_SMTP_USER");
        options.Smtp.Password = env.Get("EMAIL_SMTP_PASSWORD");
        options.Smtp.From = env.Get("EMAIL_FROM") ?? options.Smtp.From;
        var invalid = new EmailOptionsValidator().Validate(null, options);
        Assert.True(invalid.Succeeded, string.Join(" | ", invalid.Failures ?? []));

        var renderer = new BlazorEmailRenderer(NullLoggerFactory.Instance);
        var sender = new SmtpEmailSender(options, NullLogger<SmtpEmailSender>.Instance);

        foreach (var model in new IEmailModel[]
                 {
                     new CreatePasswordModel { Name = "Ana", Link = "https://www.flt.example/acceso/contrasena#ejemplo", ValidFor = TimeSpan.FromHours(1) },
                     new PasswordChangedModel { Name = "Ana", ChangedAt = DateTimeOffset.UtcNow },
                 })
        {
            var email = await renderer.RenderAsync(model);
            await sender.SendAsync(to, email);
            output.WriteLine($"Enviado «{email.Subject}» a {to} por {options.Smtp.Host}:{options.Smtp.Port}.");
        }
    }

    private sealed class LocalEnvironment(Dictionary<string, string> fromFile)
    {
        public string? Get(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value)) return value;
            return fromFile.TryGetValue(name, out var local) && local.Length > 0 ? local : null;
        }

        public static LocalEnvironment Load()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Flt.slnx"))) dir = dir.Parent;
            var values = new Dictionary<string, string>();
            var file = dir is null ? null : Path.Combine(dir.FullName, ".env");
            if (file is not null && File.Exists(file))
                foreach (var line in File.ReadAllLines(file).Where(l => !l.TrimStart().StartsWith('#') && l.Contains('=')))
                {
                    var index = line.IndexOf('=');
                    values[line[..index].Trim()] = line[(index + 1)..].Trim().Trim('"', '\'');
                }

            return new LocalEnvironment(values);
        }
    }
}
