using System.Text.RegularExpressions;
using Flt.Application.Emails;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Emails;

/// <summary>COR-02, COR-03 y COR-05: base común, versión de texto y lo que escribe el cliente.</summary>
public class EmailRenderingTests
{
    private static async Task<RenderedEmail> Render(IEmailModel model)
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IEmailRenderer>().RenderAsync(model);
    }

    public static TheoryData<string, IEmailModel> AllTemplates() => new()
    {
        { "CreatePassword", FakeModelProvider.SampleCreatePassword() },
        { "PasswordChanged", FakeModelProvider.SamplePasswordChanged() },
    };

    [Theory]
    [MemberData(nameof(AllTemplates))]
    public async Task COR_02_every_template_uses_the_common_base(string _, IEmailModel model)
    {
        var email = await Render(model);

        // Logo incrustado y nombre escrito al lado.
        Assert.Contains("src=\"cid:logo-flt\"", email.Html);
        Assert.Contains("alt=\"\"", email.Html); // el nombre ya está escrito al lado: el logo no repite texto
        Assert.Contains("FLT <span", email.Html);
        Assert.Contains("TECHNOLOGIES", email.Html);
        // Tarjeta, colores y tipografías del diseño.
        Assert.Contains("max-width: 560px", email.Html);
        Assert.Contains("#F5F7FB", email.Html);
        Assert.Contains("#D5DCEA", email.Html);
        Assert.Contains("Montserrat", email.Html);
        Assert.Contains("Inter", email.Html);
        // Pie: solo la ciudad y el teléfono.
        Assert.Contains("FLT Technologies, Santo Domingo Este<br>829-780-8056", email.Html);
        Assert.Equal(1, Regex.Count(email.Html, "Santo Domingo Este"));
    }

    [Theory]
    [MemberData(nameof(AllTemplates))]
    public async Task COR_03_it_has_an_html_part_and_a_text_part_with_the_same_data_and_reads_without_images(string _, IEmailModel model)
    {
        var email = await Render(model);

        Assert.False(string.IsNullOrWhiteSpace(email.Html));
        Assert.False(string.IsNullOrWhiteSpace(email.Text));
        Assert.False(string.IsNullOrWhiteSpace(email.Subject));
        // La única imagen es el logo, y el nombre de la empresa también está en texto.
        Assert.Equal(1, Regex.Count(email.Html, "<img "));
        Assert.StartsWith("FLT TECHNOLOGIES", email.Text);
        Assert.Contains("Hola, Ana.", email.Html);
        Assert.Contains("Hola, Ana.", email.Text);
        // El texto termina con el pie, separado como en el diseño.
        Assert.EndsWith("--\nFLT Technologies, Santo Domingo Este\n829-780-8056", email.Text.ReplaceLineEndings("\n").TrimEnd());
        Assert.DoesNotContain("<", email.Text);
    }

    [Fact]
    public async Task Create_password_follows_the_design()
    {
        var email = await Render(FakeModelProvider.SampleCreatePassword());

        Assert.Equal("Crea tu contraseña", email.Subject);
        Assert.Contains(">Crea tu contraseña</h1>", email.Html);
        Assert.Contains("Recibimos una solicitud para cambiar la contraseña de tu cuenta en el panel.", email.Html);
        Assert.Contains("href=\"https://www.flt.example/acceso/contrasena#abc123\"", email.Html);
        Assert.Contains(">Crear contraseña</a>", email.Html);
        Assert.Contains("Si el botón no abre, copia este enlace:", email.Html);
        Assert.Contains("El enlace funciona durante 1 hora y se usa una sola vez.", email.Html);
        Assert.Contains("Si no lo pediste, ignora este correo. Tu contraseña no cambiará.", email.Html);

        var text = email.Text.ReplaceLineEndings("\n");
        Assert.Contains("Crea tu contraseña\n", text);
        Assert.Contains("Crear contraseña:\nhttps://www.flt.example/acceso/contrasena#abc123\n", text);
        Assert.Contains("El enlace funciona durante 1 hora", text);
    }

    [Theory]
    [InlineData(1, "1 hora")]
    [InlineData(2, "2 horas")]
    public async Task The_validity_is_written_from_the_model(int hours, string expected)
    {
        var email = await Render(new CreatePasswordModel { Link = "https://www.flt.example/x", ValidFor = TimeSpan.FromHours(hours) });

        Assert.Contains($"El enlace funciona durante {expected} y se usa una sola vez.", email.Html);
    }

    [Fact]
    public async Task Without_a_name_there_is_no_greeting()
    {
        var email = await Render(FakeModelProvider.SampleCreatePassword(name: null));

        Assert.DoesNotContain("Hola", email.Html);
        Assert.DoesNotContain("Hola", email.Text);
    }

    [Fact]
    public async Task Password_changed_follows_the_design_with_the_date_in_santo_domingo_time()
    {
        // 20:10 UTC = 4:10 p. m. en Santo Domingo; el 22 de diciembre de 2026 es martes.
        var email = await Render(FakeModelProvider.SamplePasswordChanged());

        Assert.Equal("Tu contraseña cambió", email.Subject);
        Assert.Contains(">Tu contraseña cambió</h1>", email.Html);
        Assert.Contains("cambió el martes 22 de diciembre de 2026 a las 4:10 p. m.", email.Html);
        Assert.Contains("Cerramos tu sesión en todos los equipos. Entra otra vez con la contraseña nueva.", email.Html);
        Assert.Contains("¿No fuiste tú?", email.Html);
        Assert.Contains("“Olvidé mi contraseña”", email.Html);
        Assert.Contains("cambió el martes 22 de diciembre de 2026 a las 4:10 p. m.", email.Text);
        // «p. m.» ya termina en punto: la frase no lleva otro.
        Assert.DoesNotContain("..", email.Html);
        Assert.DoesNotContain("..", email.Text);
    }

    [Theory]
    [InlineData(2026, 3, 10, 4, 5, "martes 10 de marzo de 2026 a las 12:05 a. m.")] // 04:05 UTC = 00:05 en Santo Domingo
    [InlineData(2026, 3, 10, 16, 0, "martes 10 de marzo de 2026 a las 12:00 p. m.")]
    [InlineData(2026, 1, 1, 3, 30, "miércoles 31 de diciembre de 2025 a las 11:30 p. m.")] // cruza el año hacia atrás
    public async Task The_date_uses_a_twelve_hour_clock_and_converts_from_utc(int year, int month, int day, int hour, int minute, string expected)
    {
        var email = await Render(new PasswordChangedModel { ChangedAt = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero) });

        Assert.Contains($"cambió el {expected}", email.Html);
    }

    [Fact]
    public async Task COR_05_what_the_customer_writes_is_shown_as_text_in_the_html_and_as_is_in_the_text()
    {
        const string hostile = "<script>alert(1)</script><a href=\"http://malo.example\">clic</a>\r\nBcc: otro@example.com";
        var email = await Render(FakeModelProvider.SampleCreatePassword(name: hostile));

        Assert.DoesNotContain("<script", email.Html);
        Assert.DoesNotContain("href=\"http://malo.example\"", email.Html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", email.Html);
        Assert.Contains("&lt;a href=&quot;http://malo.example&quot;&gt;", email.Html);
        Assert.Contains(hostile.ReplaceLineEndings("\n"), email.Text.ReplaceLineEndings("\n"));
        // El asunto no lleva el nombre: no hay forma de colar encabezados.
        Assert.Equal("Crea tu contraseña", email.Subject);
        Assert.DoesNotContain('\n', email.Subject);
    }

    [Fact]
    public async Task COR_05_a_link_with_special_characters_is_escaped_inside_the_attribute()
    {
        var email = await Render(FakeModelProvider.SampleCreatePassword(link: "https://www.flt.example/a?x=1&y=\"2\"#z"));

        Assert.Contains("href=\"https://www.flt.example/a?x=1&amp;y=&quot;2&quot;#z\"", email.Html);
        Assert.Contains("https://www.flt.example/a?x=1&y=\"2\"#z", email.Text);
    }

    [Theory]
    [MemberData(nameof(MissingData))]
    public async Task COR_01_a_model_missing_required_data_is_never_rendered(IEmailModel model)
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var renderer = scope.ServiceProvider.GetRequiredService<IEmailRenderer>();

        await Assert.ThrowsAsync<InvalidEmailModelException>(() => renderer.RenderAsync(model));
    }

    public static TheoryData<IEmailModel> MissingData() => new()
    {
        new CreatePasswordModel { Link = "", ValidFor = TimeSpan.FromHours(1) },
        new CreatePasswordModel { Link = "https://www.flt.example/x", ValidFor = TimeSpan.Zero },
        new PasswordChangedModel { ChangedAt = default },
    };
}
