using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Files;
using Flt.Application.Passwords;
using Flt.Domain;
using Flt.IntegrationTests.Agenda;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Flt.Application.Visits;

namespace Flt.IntegrationTests.Orders;

/// <summary>Lo común de las pruebas de la solicitud de reparación. Hoy es martes 10 de marzo de 2026; las horas se publican para mañana (miércoles 11).</summary>
public abstract class OrdersTestBase : AgendaTestBase
{
    protected sealed class OrdersApi(ApiFactory factory, FakeTravelTimeProvider travel, FakeFileStorage storage) : IDisposable
    {
        public ApiFactory Factory { get; } = factory;
        public FakeTravelTimeProvider Travel { get; } = travel;
        public FakeFileStorage Storage { get; } = storage;
        public HttpClient Client { get; } = factory.CreateClient();

        public void Dispose() => Factory.Dispose();
    }

    /// <summary>Tarifas (base 1000, RD$50 por km) con punto de partida; el servicio de rutas mide 8.4 km y 35 minutos; hay un técnico activo.</summary>
    protected static async Task<OrdersApi> CreateOrders(Action<Dictionary<string, string?>>? configure = null, Action<IServiceCollection>? configureServices = null)
    {
        var travel = new FakeTravelTimeProvider { Seconds = 35 * 60 };
        var storage = new FakeFileStorage();
        var factory = new ApiFactory(configure: configure, configureServices: s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(travel);
            s.RemoveAll<IFileStorage>();
            s.AddSingleton<IFileStorage>(storage);
            s.RemoveAll<IUserDirectory>();
            s.AddSingleton<IUserDirectory>(new FakeDirectory());
            configureServices?.Invoke(s);
        });
        var api = new OrdersApi(factory, travel, storage);
        await SetRates(api.Client);
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        return api;
    }

    private sealed class FakeDirectory : IUserDirectory
    {
        public Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DirectoryUser>>(
        [
            new DirectoryUser(Guid.NewGuid(), "Admin", ApiFactory.AdministratorEmail, Role.Administrator, true),
            new DirectoryUser(Guid.NewGuid(), "Técnico", ApiFactory.TechnicianEmail, Role.Technician, true),
            new DirectoryUser(Guid.NewGuid(), "Técnico retirado", "retirado@flt.example", Role.Technician, false),
            new DirectoryUser(Guid.NewGuid(), "Vendedor", ApiFactory.SalespersonEmail, Role.Salesperson, true),
        ]);

        public Task<DirectoryUser?> FindAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult<DirectoryUser?>(null);

        public Task<DirectoryUser?> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken) => Task.FromResult<DirectoryUser?>(null);
    }

    protected static async Task<Guid> HoldId(HttpClient client, string start = "08:00")
    {
        var response = await Hold(client, Tomorrow, start);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    protected static async Task<Guid> KocomId(HttpClient client)
        => (await Json(await client.GetAsync("/v1/brands"))).EnumerateArray().First(b => b.GetProperty("name").GetString() == "Kocom").GetProperty("id").GetGuid();

    /// <summary>Una solicitud completa y válida; <paramref name="change"/> cambia, quita o agrega campos.</summary>
    protected static Dictionary<string, object?> Body(Guid brandId, Guid? holdId, Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["brandId"] = brandId, ["model"] = "KS-100", ["symptoms"] = new[] { "NoRing", "NoAudio" }, ["propertyType"] = "House",
            ["address"] = "Calle Duarte 12, Los Mameyes", ["city"] = "Santo Domingo Este", ["reference"] = "Casa azul, portón negro",
            ["latitude"] = 18.4861, ["longitude"] = -69.8312, ["holdId"] = holdId,
            ["name"] = "Ana Pérez", ["phone"] = "809 555 0100", ["email"] = "ana@correo.com", ["paymentMethod"] = "Cash",
            ["acceptedTerms"] = true, ["photoIds"] = Array.Empty<Guid>(),
        };
        change?.Invoke(body);
        return body;
    }

    protected static Task<HttpResponseMessage> PostRepair(HttpClient client, Dictionary<string, object?> body, string? forgedChatbotHeader = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/repairs") { Content = JsonContent.Create(body) };
        if (forgedChatbotHeader is not null) request.Headers.Add("X-Chatbot-Client", forgedChatbotHeader); // BOT-09: no debe cambiar nada
        return client.SendAsync(request);
    }

    protected static async Task<string[]> Fields(HttpResponseMessage response)
        => (await Json(response)).GetProperty("data").GetProperty("fields").EnumerateArray().Select(f => f.GetString()!).ToArray();

    protected static async Task<Guid> UploadPhoto(HttpClient client)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        part.Headers.ContentType = new("image/png");
        form.Add(part, "file", "foto.png");
        var response = await client.PostAsync("/v1/files", form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    protected static async Task<T> Query<T>(OrdersApi api, Func<Flt.Infrastructure.Persistence.FltDbContext, Task<T>> query)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>());
    }

    protected static async Task<(int Orders, int Customers, int Repairs, int Appointments)> Counts(OrdersApi api)
        => await Query(api, async db => (
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.Orders),
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.Customers),
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.RepairRequests),
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.Appointments)));

    protected static JsonElement Property(JsonElement element, string name) => element.GetProperty(name);
}
