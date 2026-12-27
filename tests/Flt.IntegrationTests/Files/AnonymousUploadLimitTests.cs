using System.Net;
using Flt.Domain.Files;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Files;

/// <summary>028.9, END-08: la subida anónima tiene su propio límite por visitante y un tope de fotos sin reclamar. Panel y chatbot no cambian.</summary>
public class AnonymousUploadLimitTests : FilesTestBase
{
    private const string TooMany = "Subiste muchas fotos en poco tiempo. Intenta de nuevo en un rato.";
    private const string Unclaimed = "Ya tienes 12 fotos sin usar. Termina tu solicitud o intenta más tarde.";

    private static async Task<HttpResponseMessage> UploadFrom(HttpClient client, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/files") { Content = Form(Jpeg()) };
        request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task END_08_the_eleventh_upload_in_an_hour_is_a_429_with_a_fixed_code_and_message()
    {
        using var api = Create();
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);

        var eleventh = await UploadFrom(api.Client, "203.0.113.5");

        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        var body = await Json(eleventh);
        Assert.Equal("SUBIDAS_DEMASIADAS", body.GetProperty("code").GetString());
        Assert.Equal(TooMany, body.GetProperty("message").GetString());
        Assert.True(body.GetProperty("data").GetProperty("retryAfterSeconds").GetInt32() > 0);
        Assert.True(eleventh.Headers.Contains("Retry-After"));
        Assert.Equal(10, (await api.Files()).Count);
    }

    [Fact]
    public async Task END_08_another_visitor_is_not_affected()
    {
        using var api = Create();
        for (var i = 0; i < 10; i++) (await UploadFrom(api.Client, "203.0.113.5")).Dispose();
        Assert.Equal(HttpStatusCode.TooManyRequests, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.6")).StatusCode);
    }

    [Fact]
    public async Task END_08_a_visitor_with_twelve_unclaimed_photos_cannot_upload_more()
    {
        using var api = Create(s => s["RateLimits:Uploads:PermitLimit"] = "100");
        for (var i = 0; i < 12; i++)
            Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);

        var thirteenth = await UploadFrom(api.Client, "203.0.113.5");

        Assert.Equal(HttpStatusCode.TooManyRequests, thirteenth.StatusCode);
        var body = await Json(thirteenth);
        Assert.Equal("FOTOS_SIN_RECLAMAR_MAXIMAS", body.GetProperty("code").GetString());
        Assert.Equal(Unclaimed, body.GetProperty("message").GetString());
        Assert.Equal(12, (await api.Files()).Count);
        Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.6")).StatusCode); // otro visitante
    }

    [Fact]
    public async Task END_08_photos_that_an_order_claimed_do_not_count()
    {
        using var api = Create(s => s["RateLimits:Uploads:PermitLimit"] = "100");
        for (var i = 0; i < 12; i++) (await UploadFrom(api.Client, "203.0.113.5")).Dispose();
        Assert.Equal(HttpStatusCode.TooManyRequests, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);

        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
            foreach (var file in await db.Set<StoredFile>().Take(3).ToListAsync()) file.LinkTo("Order", Guid.NewGuid());
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);
    }

    [Fact]
    public async Task END_08_panel_uploads_have_no_new_limit_and_do_not_count_as_anonymous()
    {
        using var api = Create();
        for (var i = 0; i < 12; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/panel/files/product-photos") { Content = Form(Jpeg()) };
            request.Headers.Add(TestAuthHandler.RoleHeader, "Salesperson");
            request.Headers.Add(TestAuthHandler.UserHeader, Guid.NewGuid().ToString());
            request.Headers.Add(TestRemoteAddressFilter.Header, "203.0.113.5");
            Assert.Equal(HttpStatusCode.Created, (await api.Client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);
    }

    [Fact]
    public void END_08_the_new_limits_are_in_the_configuration_and_a_bad_value_stops_the_api()
    {
        using var factory = new ApiFactory(configure: s => s["RateLimits:Uploads:PermitLimit"] = "0");

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var messages = new List<string>();
        for (var current = error; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        Assert.Contains("RateLimits:Uploads", string.Join(" | ", messages));
    }
}
