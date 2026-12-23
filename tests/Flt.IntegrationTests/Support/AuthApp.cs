using System.Net;
using System.Text.RegularExpressions;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Support;

/// <summary>Un usuario de prueba con su clave del segundo paso, para generar códigos.</summary>
public sealed class TestUser(string email, string password)
{
    public string Email { get; } = email;
    public string Password { get; } = password;
    public string? Secret { get; set; }
    public long? LastStep { get; set; }
}

/// <summary>
/// La API con inicio de sesión real y los tres usuarios iniciales ya creados. Ofrece los pasos del flujo
/// (contraseña, alta del segundo paso, código) para que cada prueba cuente solo lo que le importa.
/// </summary>
public sealed class AuthApp : IDisposable
{
    public ApiFactory Factory { get; }
    public TestClock Clock => Factory.Clock;

    public TestUser Technician { get; } = new(ApiFactory.TechnicianEmail, ApiFactory.DefaultPassword);
    public TestUser Salesperson { get; } = new(ApiFactory.SalespersonEmail, ApiFactory.DefaultPassword);
    public TestUser Administrator { get; } = new(ApiFactory.AdministratorEmail, ApiFactory.DefaultPassword);

    /// <summary>El envío de correos es falso: guarda lo que saldría por SMTP. Nada sale a la red.</summary>
    public FakeEmailSender Mail { get; }

    private AuthApp(ApiFactory factory, FakeEmailSender mail) => (Factory, Mail) = (factory, mail);

    public static async Task<AuthApp> StartAsync(Action<Dictionary<string, string?>>? configure = null, Action<IServiceCollection>? configureServices = null)
    {
        var mail = new FakeEmailSender();
        var app = new AuthApp(new ApiFactory(configure: configure, useTestAuthentication: false, configureServices: services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(mail);
            configureServices?.Invoke(services);
        }), mail);
        using var scope = app.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InitialUsersSeeder>().SeedAsync();
        return app;
    }

    public AuthClient NewClient()
        => new(Factory.CreateDefaultClient(new Uri("https://localhost"))); // https: las cookies son Secure

    // --- pasos del flujo ---------------------------------------------------------------------------------

    public Task<HttpResponseMessage> LoginAsync(AuthClient client, TestUser user, string? password = null)
        => client.PostAsync("/v1/auth/login", new { email = user.Email, password = password ?? user.Password });

    /// <summary>Contraseña + alta del segundo paso + primer código. Deja la sesión abierta en el cliente.</summary>
    public async Task<AuthClient> EnrollAsync(TestUser user)
    {
        var client = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, user)).StatusCode);
        var enrollment = await AuthClient.Json(await client.PostAsync("/v1/auth/second-step/enrollment"));
        user.Secret = enrollment.GetProperty("secretKey").GetString();
        var confirm = await client.PostAsync("/v1/auth/second-step/enrollment/confirm", new { code = NextCode(user) });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        return client;
    }

    /// <summary>Contraseña + código. Requiere que el usuario ya tenga el segundo paso dado de alta.</summary>
    public async Task<AuthClient> SignInAsync(TestUser user)
    {
        var client = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, user)).StatusCode);
        var second = await client.PostAsync("/v1/auth/second-step", new { code = NextCode(user) });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        return client;
    }

    /// <summary>
    /// El código del intervalo actual. Si ese intervalo ya se usó, adelanta el reloj al siguiente:
    /// un código no se usa dos veces, y así las pruebas no esperan de verdad.
    /// </summary>
    public string NextCode(TestUser user)
    {
        var step = Totp.StepFor(Clock.UtcNow);
        if (user.LastStep is { } last && step <= last)
        {
            Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds * (last - step + 1)));
            step = Totp.StepFor(Clock.UtcNow);
        }
        user.LastStep = step;
        return Totp.ComputeCode(user.Secret!, step);
    }

    /// <summary>Un código de seis dígitos que seguro no es válido en la ventana de ±1 intervalo.</summary>
    public string WrongCode(TestUser user)
    {
        var step = Totp.StepFor(Clock.UtcNow);
        var valid = Enumerable.Range(-3, 7).Select(o => Totp.ComputeCode(user.Secret!, step + o)).ToHashSet();
        return Enumerable.Range(0, 1_000_000).Select(n => n.ToString("D6")).First(c => !valid.Contains(c));
    }

    // --- base de datos -----------------------------------------------------------------------------------

    public async Task<T> WithDbAsync<T>(Func<FltIdentityDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>());
    }

    public Task<User> FindUserAsync(TestUser user)
        => WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == user.Email));

    public async Task UpdateUserAsync(TestUser user, Action<User> change)
        => await WithDbAsync(async db =>
        {
            var entity = await db.Users.SingleAsync(u => u.Email == user.Email);
            change(entity);
            await db.SaveChangesAsync();
            return 0;
        });

    // --- correos ------------------------------------------------------------------------------------------

    /// <summary>Corre una vuelta del envío de correos (la tarea de fondo está apagada en las pruebas).</summary>
    public async Task<int> DispatchEmailsAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().RunOnceAsync();
    }

    /// <summary>Los correos del buzón de prueba para ese destinatario, del más viejo al más nuevo.</summary>
    public IReadOnlyList<RenderedEmail> MailTo(string recipient)
        => Mail.Sent.Where(s => s.Recipient == recipient).Select(s => s.Email).ToList();

    /// <summary>El token del enlace «crear contraseña» que trae un correo (viene después del #).</summary>
    public static string TokenIn(RenderedEmail email)
    {
        var match = Regex.Match(email.Text, @"https://www\.flt\.example/acceso/contrasena#(?<token>[A-Za-z0-9_.\-]+)");
        Assert.True(match.Success, "El correo no trae el enlace de crear contraseña.");
        return match.Groups["token"].Value;
    }

    /// <summary>Pide el enlace como lo haría la persona, envía el correo y devuelve su token.</summary>
    public async Task<string> RequestPasswordTokenAsync(TestUser user)
    {
        var before = MailTo(user.Email).Count;
        var response = await NewClient().PostAsync("/v1/auth/password/link", new { email = user.Email });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await DispatchEmailsAsync();
        var emails = MailTo(user.Email);
        Assert.Equal(before + 1, emails.Count);
        return TokenIn(emails[^1]);
    }

    public Task<HttpResponseMessage> SetPasswordAsync(string? token, string? password, string? confirm = null)
        => NewClient().SendAsync(HttpMethod.Put, "/v1/auth/password", new { token, newPassword = password, confirmPassword = confirm ?? password });

    public void Dispose() => Factory.Dispose();
}
