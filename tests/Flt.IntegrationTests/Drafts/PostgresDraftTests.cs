using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Chatbot;
using Flt.Application.Common;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Catalog;
using Flt.Domain.Drafts;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// Borradores del chatbot (028.5) contra PostgreSQL real: dos envíos a la vez del mismo borrador dan una sola orden, la última unidad con dos
/// borradores distintos es de uno solo, y las creaciones a la vez respetan el código único y el máximo de abiertos. Necesita Docker.
/// </summary>
[Trait("Category", "Postgres")]
public class PostgresDraftTests : IAsyncLifetime
{
    private const string Conversation = "whatsapp-8095550100-1";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly TestClock _clock = new();

    public Task InitializeAsync()
    {
        _clock.Set(DateTimeOffset.UtcNow);
        return _postgres.StartAsync();
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private WebApplicationFactory<Program> NewApi(Action<IServiceCollection>? configureServices = null) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Testing");
        b.UseSetting("ConnectionStrings:Flt", _postgres.GetConnectionString());
        b.UseSetting("Database:MigrateOnStartup", "true");
        b.UseSetting("InitialUsers:Administrator:Email", ApiFactory.AdministratorEmail);
        b.UseSetting("InitialUsers:Technician:Email", ApiFactory.TechnicianEmail);
        b.UseSetting("InitialUsers:Salesperson:Email", ApiFactory.SalespersonEmail);
        b.UseSetting("InitialUsers:DefaultPassword", ApiFactory.DefaultPassword);
        ApiFactory.UseStorage(b);
        b.UseSetting("Auth:SigningKey", ApiFactory.SigningKey);
        b.UseSetting("Auth:SessionCleanup:Enabled", "false");
        b.UseSetting("Emails:Dispatch:Enabled", "false");
        b.UseSetting("Web:BaseUrl", "https://www.flt.example");
        b.UseSetting("RateLimits:Public:PermitLimit", "100000");
        b.UseSetting("RateLimits:Orders:PermitLimit", "100000");
        b.UseSetting("RateLimits:DraftLinks:PermitLimit", "100000");
        b.UseSetting("RateLimits:Chatbot:PermitLimit", "100000");
        b.UseSetting("RateLimits:ChatbotKey:PermitLimit", "100000");
        b.UseSetting("RateLimits:ChatbotDrafts:PermitLimit", "100000");
        b.UseSetting("Notices:WebhookUrl", "https://n8n.example.test/webhook/flt");
        b.UseSetting("Notices:SigningSecret", "secreto-de-pruebas-0123456789-abcdef");
        b.ConfigureServices(s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(new FakeTravelTimeProvider { Seconds = 35 * 60 });
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(_clock);
            s.RemoveAll<Flt.Application.Files.IFileStorage>();
            s.AddSingleton<Flt.Application.Files.IFileStorage>(new FakeFileStorage());
            configureServices?.Invoke(s);
        });
    });

    private DateOnly Tomorrow => DateOnly.FromDateTime(_clock.SantoDomingoNow.DateTime).AddDays(1);

    private async Task<Guid> SeedPoint(WebApplicationFactory<Program> api, int capacity = 10, string name = "Punto de prueba")
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var point = PickupPoint.Create(name, "Calle Ficticia 123, Santo Domingo Este", capacity, 18.4861, -69.8312);
        db.PickupPoints.Add(point);
        db.AvailabilityBlocks.Add(AvailabilityBlock.Create(Area.Electronics, Tomorrow, new TimeOnly(8, 0), new TimeOnly(17, 0), point.Id));
        await db.SaveChangesAsync();
        return point.Id;
    }

    private static async Task<Guid> SeedProduct(WebApplicationFactory<Program> api, int stock, string name = "Teléfono de prueba")
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var product = Product.Create(new ProductInput(Area.Electronics, name, null, ProductCategory.Mobile, null, 18500m, stock, 0, true, null, null, [], ProductUsage.New, null), DateTime.UtcNow);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    private static async Task<string> NewKey(WebApplicationFactory<Program> api)
    {
        using var scope = api.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IApiKeyService>().CreateAsync(new CreateApiKeyRequest("n8n"), Guid.NewGuid(), CancellationToken.None)).Secret;
    }

    private static Task<HttpResponseMessage> CreateElectronicsDraft(WebApplicationFactory<Program> api, string key, Guid point, Guid product, string idempotencyKey, string conversation = Conversation)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/drafts/electronics")
        {
            Content = JsonContent.Create(new { idempotencyKey, pickupPointId = point, items = new[] { new { productId = product, quantity = 1 } } }),
        };
        request.Headers.Add("X-Api-Key", key);
        request.Headers.Add("X-Conversation-Id", conversation);
        return api.CreateClient().SendAsync(request);
    }

    private static async Task<string> CodeOf(HttpResponseMessage created)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = (await Body(created)).GetProperty("link").GetString()!;
        return link[(link.LastIndexOf('/') + 1)..];
    }

    private Task<HttpResponseMessage> Complete(WebApplicationFactory<Program> api, string code, string name = "Ana Pérez", string start = "10:00")
        => api.CreateClient().PostAsJsonAsync($"/v1/drafts/{code}/complete", new
        {
            name, phone = "8095550100", email = "ana@correo.com", paymentMethod = "Cash", acceptedTerms = true, date = Tomorrow.ToString("yyyy-MM-dd"), start,
        });

    private static async Task<JsonElement> Body(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task<T> Read<T>(WebApplicationFactory<Program> api, Func<FltDbContext, Task<T>> query)
    {
        using var scope = api.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }

    [Fact]
    public async Task BOR_05_six_submits_of_the_same_draft_at_once_create_one_order_and_all_get_that_order()
    {
        using var api = NewApi();
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 5);
        var key = await NewKey(api);
        var code = await CodeOf(await CreateElectronicsDraft(api, key, point, product, "k-1"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Complete(api, code)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var orderIds = new List<Guid>();
        foreach (var response in responses) orderIds.Add((await Body(response)).GetProperty("orderId").GetGuid());
        Assert.Single(orderIds.Distinct());
        Assert.Equal((1, 1, 1), await Read(api, async db => (await db.Orders.CountAsync(), await db.OrderLines.CountAsync(), await db.PickupBookings.CountAsync())));
        Assert.Equal(4, await Read(api, db => db.Products.Where(p => p.Id == product).Select(p => p.Stock).SingleAsync())); // bajó una sola vez
        var draft = await Read(api, db => db.OrderDrafts.AsNoTracking().SingleAsync());
        Assert.Equal((DraftStatus.Completed, orderIds[0]), (draft.Status, draft.OrderId));
    }

    [Fact]
    public async Task BOR_04_two_drafts_for_the_last_unit_completed_at_once_give_the_unit_to_only_one()
    {
        using var api = NewApi();
        var north = await SeedPoint(api, 5, "Punto Norte");
        var south = await SeedPoint(api, 5, "Punto Sur");
        var product = await SeedProduct(api, stock: 1);
        var key = await NewKey(api);
        var first = await CodeOf(await CreateElectronicsDraft(api, key, north, product, "k-1", "conversacion-a"));
        var second = await CodeOf(await CreateElectronicsDraft(api, key, south, product, "k-2", "conversacion-b"));

        var responses = await Task.WhenAll(Complete(api, first, "Ana"), Complete(api, second, "Beto"));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var lost = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var body = await Body(lost);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", body.GetProperty("code").GetString());
        Assert.Equal(0, body.GetProperty("data").GetProperty("lines")[0].GetProperty("available").GetInt32());
        Assert.Equal(0, await Read(api, db => db.Products.Where(p => p.Id == product).Select(p => p.Stock).SingleAsync()));
        Assert.Equal((1, 1), await Read(api, async db => (await db.Orders.CountAsync(), await db.PickupBookings.CountAsync())));
        Assert.Equal(1, await Read(api, db => db.OrderDrafts.CountAsync(d => d.Status == DraftStatus.Open))); // el que perdió sigue abierto
    }

    [Fact]
    public async Task BOR_03_the_same_creation_code_sent_four_times_at_once_leaves_one_draft_and_the_same_link()
    {
        using var api = NewApi();
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 5);
        var key = await NewKey(api);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateElectronicsDraft(api, key, point, product, "mismo-codigo")));

        var codes = new List<string>();
        foreach (var response in responses) codes.Add(await CodeOf(response));
        Assert.Single(codes.Distinct());
        Assert.Equal(1, await Read(api, db => db.OrderDrafts.CountAsync()));
    }

    [Fact]
    public async Task BOR_08_six_different_creations_at_once_in_one_conversation_leave_exactly_three_open()
    {
        using var api = NewApi();
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 50);
        var key = await NewKey(api);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => CreateElectronicsDraft(api, key, point, product, $"codigo-{i}")));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal("BORRADORES_ABIERTOS_MAXIMOS", (await Body(rejected)).GetProperty("code").GetString());
        }

        Assert.Equal(3, await Read(api, db => db.OrderDrafts.CountAsync()));
    }

    [Fact]
    public async Task BOR_08_eight_photo_uploads_at_once_in_one_conversation_leave_exactly_three_unclaimed()
    {
        using var api = NewApi();
        var key = await NewKey(api);

        Task<HttpResponseMessage> Upload()
        {
            var form = new MultipartFormDataContent();
            var part = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
            part.Headers.ContentType = new("image/png");
            form.Add(part, "file", "foto.png");
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/files") { Content = form };
            request.Headers.Add("X-Api-Key", key);
            request.Headers.Add("X-Conversation-Id", Conversation);
            return api.CreateClient().SendAsync(request);
        }

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Upload()));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal("FOTOS_SIN_RECLAMAR_MAXIMAS", (await Body(rejected)).GetProperty("code").GetString());
        }

        Assert.Equal(3, await Read(api, db => db.Files.CountAsync()));
    }

    [Fact]
    public async Task BOR_08_a_draft_purged_after_five_days_leaves_its_completed_order_untouched_in_postgres()
    {
        using var api = NewApi();
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 5);
        var key = await NewKey(api);
        var code = await CodeOf(await CreateElectronicsDraft(api, key, point, product, "k-1"));
        Assert.Equal(HttpStatusCode.OK, (await Complete(api, code)).StatusCode);

        _clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromDays(5));
        using (var scope = api.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<Flt.Application.Drafts.IOrderDraftService>().ExpireAndPurgeAsync(CancellationToken.None));

        Assert.Equal(0, await Read(api, db => db.OrderDrafts.CountAsync()));
        Assert.Equal(1, await Read(api, db => db.Orders.CountAsync(o => o.DraftId != null)));
    }

    // --- 028.6: el aviso de orden completada contra PostgreSQL ----------------------------------------------

    [Fact]
    public async Task AVI_01_six_submits_of_the_same_draft_at_once_leave_one_order_and_one_notice()
    {
        using var api = NewApi();
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 5);
        var key = await NewKey(api);
        var code = await CodeOf(await CreateElectronicsDraft(api, key, point, product, "k-1"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Complete(api, code)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal((1, 1), await Read(api, async db => (await db.Orders.CountAsync(), await db.OrderNotices.CountAsync())));
        var orderId = (await Body(responses[0])).GetProperty("orderId").GetGuid();
        var notice = await Read(api, db => db.OrderNotices.AsNoTracking().SingleAsync());
        Assert.Equal((orderId, Flt.Domain.Notices.NoticeStatus.Pending), (notice.OrderId, notice.Status));
    }

    [Fact]
    public async Task AVI_01_the_database_itself_refuses_a_second_notice_for_the_same_order()
    {
        using var api = NewApi();
        var orderId = Guid.NewGuid();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        db.OrderNotices.Add(Flt.Domain.Notices.OrderNotice.Create(Guid.NewGuid(), orderId, Guid.NewGuid(), "{}", DateTime.UtcNow));
        await db.SaveChangesAsync();
        db.OrderNotices.Add(Flt.Domain.Notices.OrderNotice.Create(Guid.NewGuid(), orderId, Guid.NewGuid(), "{}", DateTime.UtcNow));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AVI_05_the_due_notices_are_found_sent_and_retried_with_postgres_dates()
    {
        var sent = new List<Flt.Application.Notices.WebhookMessage>();
        var fail = true;
        var sender = new FakeSender(m => { sent.Add(m); return fail ? new Flt.Application.Notices.WebhookResult(false, "HTTP 500") : new Flt.Application.Notices.WebhookResult(true, null); });
        using var api = NewApi(s =>
        {
            s.RemoveAll<Flt.Application.Notices.IWebhookSender>();
            s.AddSingleton<Flt.Application.Notices.IWebhookSender>(sender);
        });
        var point = await SeedPoint(api);
        var product = await SeedProduct(api, stock: 5);
        var key = await NewKey(api);
        var code = await CodeOf(await CreateElectronicsDraft(api, key, point, product, "k-1"));
        Assert.Equal(HttpStatusCode.OK, (await Complete(api, code)).StatusCode);

        async Task<int> Run()
        {
            using var scope = api.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<Flt.Application.Notices.IOrderNoticeService>().SendDueAsync(CancellationToken.None);
        }

        Assert.Equal(1, await Run());
        Assert.Equal(0, await Run()); // espera 1 minuto
        _clock.Advance(TimeSpan.FromMinutes(1));
        fail = false;
        Assert.Equal(1, await Run());

        var notice = await Read(api, db => db.OrderNotices.AsNoTracking().SingleAsync());
        Assert.Equal((Flt.Domain.Notices.NoticeStatus.Sent, 2), (notice.Status, notice.Attempts));
        Assert.Single(sent.Select(m => m.NoticeId).Distinct());
    }

    private sealed class FakeSender(Func<Flt.Application.Notices.WebhookMessage, Flt.Application.Notices.WebhookResult> respond) : Flt.Application.Notices.IWebhookSender
    {
        public Task<Flt.Application.Notices.WebhookResult> SendAsync(Flt.Application.Notices.WebhookMessage message, CancellationToken cancellationToken) => Task.FromResult(respond(message));
    }
}
