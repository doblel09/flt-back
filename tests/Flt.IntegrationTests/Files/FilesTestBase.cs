using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Flt.Application.Files;
using Flt.Domain.Files;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace Flt.IntegrationTests.Files;

public abstract class FilesTestBase
{
    protected sealed class Api(ApiFactory factory, FakeFileStorage storage) : IDisposable
    {
        public ApiFactory Factory { get; } = factory;
        public FakeFileStorage Storage { get; } = storage;
        public HttpClient Client { get; } = factory.CreateClient(new() { AllowAutoRedirect = false });

        public void Dispose() => Factory.Dispose();

        public async Task<List<StoredFile>> Files()
        {
            using var scope = Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<FltDbContext>().Set<StoredFile>().AsNoTracking().ToListAsync();
        }
    }

    protected static Api Create(Action<Dictionary<string, string?>>? configure = null)
    {
        var storage = new FakeFileStorage();
        return new Api(new ApiFactory(configure: configure, configureServices: s =>
        {
            s.RemoveAll<IFileStorage>();
            s.AddSingleton<IFileStorage>(storage);
        }), storage);
    }

    private static byte[] Encode(int width, int height, SKColor color, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>Un JPG válido. Con <paramref name="withGps"/> trae un bloque EXIF (APP1) con GPS y el nombre del teléfono.</summary>
    protected static byte[] Jpeg(int width = 64, int height = 48, bool withGps = false)
    {
        var jpeg = Encode(width, height, new SKColor(200, 30, 30), SKEncodedImageFormat.Jpeg);
        if (!withGps) return jpeg;

        // TIFF mínimo (little endian, sin entradas) seguido de los datos que no deben sobrevivir.
        var payload = new List<byte>("Exif\0\0"u8.ToArray());
        payload.AddRange([(byte)'I', (byte)'I', 0x2A, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        payload.AddRange("GPSLatitude=18.4861 GPSLongitude=-69.8312 Make=SecretPhone"u8.ToArray());
        var length = payload.Count + 2;
        var segment = new List<byte> { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) };
        segment.AddRange(payload);
        return [.. jpeg[..2], .. segment, .. jpeg[2..]]; // justo después de SOI
    }

    protected static byte[] Png(int width = 32, int height = 32) => Encode(width, height, new SKColor(10, 120, 200), SKEncodedImageFormat.Png);

    protected static MultipartFormDataContent Form(byte[] content, string fileName = "foto.jpg", string contentType = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(part, "file", fileName);
        return form;
    }

    protected static Task<HttpResponseMessage> Upload(HttpClient client, byte[] content, string fileName = "foto.jpg", string contentType = "image/jpeg")
        => client.PostAsync("/v1/files", Form(content, fileName, contentType));

    protected static HttpRequestMessage Get(string url, string? role = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (role is not null)
        {
            request.Headers.Add(TestAuthHandler.RoleHeader, role);
            request.Headers.Add(TestAuthHandler.UserHeader, Guid.NewGuid().ToString());
        }

        return request;
    }

    protected static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    protected static async Task<string> Code(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString()!;

    protected static async Task<Guid> UploadOk(HttpClient client, byte[]? content = null)
    {
        var response = await Upload(client, content ?? Jpeg());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }
}
