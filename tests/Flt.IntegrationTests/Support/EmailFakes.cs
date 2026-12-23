using Flt.Application.Emails;
using Flt.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Support;

/// <summary>Envío de prueba: guarda lo entregado y falla a pedido, sin tocar ningún proveedor.</summary>
public sealed class FakeEmailSender : IEmailSender
{
    private readonly Queue<Exception> _failures = new();
    private readonly object _lock = new();

    public List<(string Recipient, RenderedEmail Email)> Sent { get; } = [];

    public int Calls { get; private set; }

    /// <summary>Los próximos envíos fallan con estas excepciones, en orden; después responde bien.</summary>
    public void FailNext(params Exception[] failures)
    {
        lock (_lock) foreach (var failure in failures) _failures.Enqueue(failure);
    }

    public void FailNext(int times, EmailFailureReason reason)
        => FailNext(Enumerable.Range(0, times).Select(_ => (Exception)new EmailDeliveryException(reason, "falló")).ToArray());

    public Task SendAsync(string recipient, RenderedEmail email, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            Calls++;
            if (_failures.Count > 0) throw _failures.Dequeue();
            Sent.Add((recipient, email));
        }

        return Task.CompletedTask;
    }
}

/// <summary>Arma el modelo de una plantilla como lo haría el proveedor real (el 005 trae los suyos).</summary>
public sealed class FakeModelProvider(EmailTemplate template, Func<OutgoingEmail, IEmailModel> build) : IEmailModelProvider
{
    public EmailTemplate Template => template;

    public Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
        => Task.FromResult(build(email));

    public static FakeModelProvider CreatePassword(Func<OutgoingEmail, CreatePasswordModel>? build = null)
        => new(EmailTemplate.CreatePassword, build is null ? _ => SampleCreatePassword() : e => build(e));

    public static FakeModelProvider PasswordChanged(Func<OutgoingEmail, PasswordChangedModel>? build = null)
        => new(EmailTemplate.PasswordChanged, build is null ? _ => SamplePasswordChanged() : e => build(e));

    public static CreatePasswordModel SampleCreatePassword(string? name = "Ana", string link = "https://www.flt.example/acceso/contrasena#abc123")
        => new() { Name = name, Link = link, ValidFor = TimeSpan.FromHours(1) };

    public static PasswordChangedModel SamplePasswordChanged(string? name = "Ana")
        => new() { Name = name, ChangedAt = new DateTimeOffset(2026, 12, 22, 20, 10, 0, TimeSpan.Zero) };
}

public static class EmailTestApp
{
    /// <summary>API con un envío falso y los proveedores de modelo dados (por omisión, uno por plantilla).</summary>
    public static ApiFactory Create(FakeEmailSender sender, IEnumerable<IEmailModelProvider>? providers = null,
        Action<Dictionary<string, string?>>? configure = null)
    {
        var all = (providers ?? [FakeModelProvider.CreatePassword(), FakeModelProvider.PasswordChanged()]).ToList();
        return new ApiFactory(configure: configure, configureServices: services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(sender);
            services.RemoveAll<IEmailModelProvider>(); // los de verdad (005) salen: aquí mandan los de prueba
            foreach (var provider in all) services.AddSingleton(provider);
        });
    }
}
