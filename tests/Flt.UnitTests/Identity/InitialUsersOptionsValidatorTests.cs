using Flt.Infrastructure.Identity;

namespace Flt.UnitTests.Identity;

public class InitialUsersOptionsValidatorTests
{
    private const string StrongPassword = "Clave-Larga-Segura-91!";

    private static InitialUsersOptions Valid() => new()
    {
        Administrator = { Email = "admin@flt.example" },
        Technician = { Email = "tecnico@flt.example" },
        Salesperson = { Email = "ventas@flt.example" },
        DefaultPassword = StrongPassword,
    };

    private static string[] Failures(InitialUsersOptions options)
    {
        var result = new InitialUsersOptionsValidator().Validate(null, options);
        return result.Failed ? result.Failures!.ToArray() : [];
    }

    [Fact]
    public void Valid_options_pass() => Assert.Empty(Failures(Valid()));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-un-correo")]
    public void A_missing_or_malformed_email_fails_and_names_the_key(string? email)
    {
        var options = Valid();
        options.Technician.Email = email;

        Assert.Contains(Failures(options), f => f.Contains("InitialUsers:Technician:Email"));
    }

    [Fact]
    public void Repeated_emails_fail_even_if_they_differ_in_case()
    {
        var options = Valid();
        options.Salesperson.Email = "ADMIN@flt.example";

        Assert.Contains(Failures(options), f => f.Contains("distintos"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Corta-1!")]
    [InlineData("todo-en-minusculas-123!")]
    [InlineData("SIN-MINUSCULAS-123!")]
    [InlineData("Sin-Numeros-Aqui-!!")]
    [InlineData("SinSimbolos123456")]
    [InlineData("cambia-esto")]
    [InlineData("Cambia-Esto-1234567!")]
    public void A_missing_weak_or_placeholder_password_fails(string? password)
    {
        var options = Valid();
        options.DefaultPassword = password;

        Assert.Contains(Failures(options), f => f.Contains("InitialUsers:DefaultPassword"));
    }

    [Fact]
    public void The_failure_messages_never_include_the_password()
    {
        var options = Valid();
        options.DefaultPassword = "corta";

        Assert.DoesNotContain(Failures(options), f => f.Contains("corta"));
    }
}
