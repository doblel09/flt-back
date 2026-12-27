using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Files;

/// <summary>028.95, APD-05: la foto anónima guarda el hash con clave de la dirección, no la dirección. Los topes siguen igual.</summary>
public class UploadAddressHashTests : FilesTestBase
{
    private static async Task<HttpResponseMessage> UploadFrom(HttpClient client, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/files") { Content = Form(Jpeg()) };
        request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task APD_05_the_file_keeps_the_keyed_hash_and_not_the_address()
    {
        using var api = Create();
        (await UploadFrom(api.Client, "203.0.113.5")).Dispose();
        (await UploadFrom(api.Client, "203.0.113.5")).Dispose();
        (await UploadFrom(api.Client, "203.0.113.6")).Dispose();

        var stored = (await api.Files()).OrderBy(f => f.CreatedAtUtc).ThenBy(f => f.Id).Select(f => f.UploadedByVisitor).ToList();

        Assert.All(stored, v => Assert.False(string.IsNullOrEmpty(v)));
        Assert.All(stored, v => Assert.DoesNotContain("203.0.113", v!));
        Assert.Equal(2, stored.Distinct().Count());
        Assert.Equal(2, stored.GroupBy(v => v).Max(g => g.Count()));
    }

    [Fact]
    public async Task APD_05_the_caps_of_unclaimed_photos_and_uploads_per_hour_still_apply()
    {
        using var api = Create(s => s["RateLimits:Uploads:PermitLimit"] = "100");
        for (var i = 0; i < 12; i++)
            Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.5")).StatusCode);

        var thirteenth = await UploadFrom(api.Client, "203.0.113.5");

        Assert.Equal(HttpStatusCode.TooManyRequests, thirteenth.StatusCode);
        Assert.Equal("FOTOS_SIN_RECLAMAR_MAXIMAS", (await Json(thirteenth)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Created, (await UploadFrom(api.Client, "203.0.113.6")).StatusCode);
    }
}
