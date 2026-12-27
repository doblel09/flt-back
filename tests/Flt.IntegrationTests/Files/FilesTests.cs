using System.Net;
using System.Net.Http.Headers;
using Flt.Application.Files;
using Flt.Domain.Files;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Flt.IntegrationTests.Files;

public class FilesTests : FilesTestBase
{
    [Fact]
    public async Task ARC_01_a_customer_photo_is_stored_in_the_object_storage_and_the_database_keeps_only_its_key()
    {
        using var api = Create();

        var response = await Upload(api.Client, Jpeg(), "mi puerta.jpg");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("CustomerPhoto", body.GetProperty("purpose").GetString());
        Assert.Equal("image/jpeg", body.GetProperty("contentType").GetString());
        var rows = await api.Files();
        var row = Assert.Single(rows);
        Assert.Equal(body.GetProperty("id").GetGuid(), row.Id);
        Assert.Equal("mi puerta.jpg", row.FileName);
        Assert.StartsWith("customer-photos/", row.Key);
        Assert.Contains(row.Key, api.Storage.Objects.Keys);
        Assert.Equal(api.Storage.Objects[row.Key].Length, row.Size);
        Assert.False(row.IsLinked);
    }

    [Fact]
    public async Task ARC_01_a_product_photo_needs_a_panel_session_and_is_stored_too()
    {
        using var api = Create();

        var anonymous = await api.Client.PostAsync("/v1/panel/files/product-photos", Form(Jpeg()));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/panel/files/product-photos") { Content = Form(Jpeg()) };
        request.Headers.Add(TestAuthHandler.RoleHeader, "Salesperson");
        request.Headers.Add(TestAuthHandler.UserHeader, Guid.NewGuid().ToString());
        var response = await api.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith("product-photos/", Assert.Single(await api.Files()).Key);
    }

    [Fact]
    public async Task ARC_02_the_temporary_url_is_a_redirect_to_a_read_only_url_for_that_one_file_with_a_short_life()
    {
        using var api = Create();
        var id = await UploadOk(api.Client, Png());
        var file = Assert.Single(await api.Files());

        var response = await api.Client.SendAsync(Get($"/v1/files/{id}", "Technician"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.Contains(file.Key, location);
        Assert.Equal(TimeSpan.FromSeconds(600), api.Storage.LastUrlLifetime);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ARC_02_the_life_of_the_url_comes_from_the_configuration()
    {
        using var api = Create(s => s["Storage:UrlTtlSeconds"] = "30");
        var id = await UploadOk(api.Client);

        await api.Client.SendAsync(Get($"/v1/files/{id}", "Administrator"));

        Assert.Equal(TimeSpan.FromSeconds(30), api.Storage.LastUrlLifetime);
    }

    [Fact]
    public async Task ARC_02_a_product_photo_is_public()
    {
        using var api = Create();
        var upload = new HttpRequestMessage(HttpMethod.Post, "/v1/panel/files/product-photos") { Content = Form(Jpeg()) };
        upload.Headers.Add(TestAuthHandler.RoleHeader, "Salesperson");
        upload.Headers.Add(TestAuthHandler.UserHeader, Guid.NewGuid().ToString());
        var id = (await Json(await api.Client.SendAsync(upload))).GetProperty("id").GetGuid();

        var response = await api.Client.GetAsync($"/v1/files/{id}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task ARC_03_a_customer_photo_is_denied_without_a_panel_session()
    {
        using var api = Create();
        var id = await UploadOk(api.Client);

        var response = await api.Client.GetAsync($"/v1/files/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("ACCESO_DENEGADO", await Code(response));
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task ARC_03_an_unknown_file_is_not_found_with_a_fixed_code()
    {
        using var api = Create();

        var response = await api.Client.SendAsync(Get($"/v1/files/{Guid.NewGuid()}", "Administrator"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ARCHIVO_NO_ENCONTRADO", await Code(response));
    }

    [Fact]
    public async Task ARC_04_a_pdf_renamed_as_png_is_rejected_by_its_real_content_and_nothing_is_stored()
    {
        using var api = Create();

        var response = await Upload(api.Client, "%PDF-1.7\n1 0 obj\n"u8.ToArray(), "foto.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(response));
        Assert.Empty(await api.Files());
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_02_a_program_renamed_as_jpg_is_rejected()
    {
        using var api = Create();
        var program = new byte[2048];
        program[0] = 0x4D;
        program[1] = 0x5A; // MZ

        var response = await Upload(api.Client, program, "foto.jpg", "image/jpeg");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(response));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_02_a_real_image_with_a_wrong_name_and_type_is_accepted_because_only_the_content_counts()
    {
        using var api = Create();

        var response = await Upload(api.Client, Png(), "documento.pdf", "application/pdf");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("image/png", body.GetProperty("contentType").GetString());
        Assert.EndsWith(".png", Assert.Single(await api.Files()).Key);
    }

    [Fact]
    public async Task IMG_02_a_header_that_looks_like_jpeg_but_cannot_be_opened_is_rejected()
    {
        using var api = Create();
        var broken = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };

        var response = await Upload(api.Client, broken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(response));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_02_heic_is_rejected_with_a_message_that_tells_how_to_fix_it()
    {
        using var api = Create();
        var heic = new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c', 0, 0, 0, 0 };

        var response = await Upload(api.Client, heic, "foto.heic", "image/heic");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(response));
        Assert.Contains("JPG", (await Json(response)).GetProperty("message").GetString());
    }

    [Fact]
    public async Task IMG_03_a_photo_of_10_1_MB_is_rejected()
    {
        using var api = Create();
        var big = Jpeg();
        Array.Resize(ref big, (int)(10.1 * 1024 * 1024)); // la firma es válida; pesa más del límite

        var response = await Upload(api.Client, big);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_DEMASIADO_GRANDE", await Code(response));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_03_a_photo_of_exactly_10_MB_is_not_cut_for_its_size()
    {
        using var api = Create();
        var exact = Jpeg();
        Array.Resize(ref exact, 10 * 1024 * 1024);

        var response = await Upload(api.Client, exact);

        // Pesa justo lo permitido: pasa el tamaño; lo que sea después no es por su peso.
        Assert.NotEqual("ARCHIVO_DEMASIADO_GRANDE", (await Json(response)).TryGetProperty("code", out var code) ? code.GetString() : response.StatusCode.ToString());
    }

    [Fact]
    public async Task IMG_03_a_request_over_12_MB_is_cut_without_reading_it_whole()
    {
        using var api = Create();
        var huge = new byte[13 * 1024 * 1024];

        var response = await api.Client.PostAsync("/v1/files", Form(huge));

        Assert.True(response.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest);
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_03_a_request_without_a_file_is_rejected_with_a_fixed_code()
    {
        using var api = Create();

        var response = await api.Client.PostAsync("/v1/files", new MultipartFormDataContent { { new StringContent("hola"), "otro" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_FALTANTE", await Code(response));
    }

    [Fact]
    public async Task IMG_03_a_request_that_is_not_a_form_is_rejected_cleanly()
    {
        using var api = Create();

        var response = await api.Client.PostAsync("/v1/files", new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = MediaTypeHeaderValue.Parse("application/octet-stream") } });

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task IMG_04_the_stored_image_has_no_gps_and_no_other_hidden_data()
    {
        using var api = Create();
        var original = Jpeg(withGps: true);
        Assert.True(original.AsSpan().IndexOf("SecretPhone"u8) >= 0); // la prueba parte de una foto con GPS

        await UploadOk(api.Client, original);

        var stored = api.Storage.Objects.Values.Single();
        using var info = SKCodec.Create(new MemoryStream(stored))!;
        Assert.False(stored.AsSpan().IndexOf("Exif"u8) >= 0, "La imagen guardada no debe traer EXIF.");
        Assert.False(stored.AsSpan().IndexOf("GPSLatitude"u8) >= 0);
        Assert.False(stored.AsSpan().IndexOf("SecretPhone"u8) >= 0);
        Assert.Equal(64, info.Info.Width);
        Assert.Equal(48, info.Info.Height);
    }

    [Fact]
    public async Task IMG_06_a_phone_photo_taken_upright_is_stored_upright_and_without_exif()
    {
        using var api = Create();
        // 48×32 con EXIF "RightTop" (la del celular en vertical): rojo arriba-izq, azul abajo-izq, en la foto original.
        using var source = new SKBitmap(48, 32);
        source.Erase(new SKColor(128, 128, 128));
        using (var canvas = new SKCanvas(source))
        {
            using var red = new SKPaint { Color = new SKColor(230, 20, 20) };
            using var blue = new SKPaint { Color = new SKColor(20, 20, 230) };
            canvas.DrawRect(0, 0, 16, 16, red);
            canvas.DrawRect(0, 16, 16, 16, blue);
        }

        using var image = SKImage.FromBitmap(source);
        var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 100).ToArray();
        byte[] payload = [.. "Exif\0\0"u8.ToArray(), (byte)'I', (byte)'I', 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0];
        var length = payload.Length + 2;
        byte[] withExif = [.. jpeg[..2], 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF), .. payload, .. jpeg[2..]];

        await UploadOk(api.Client, withExif);

        using var stored = SKBitmap.Decode(api.Storage.Objects.Values.Single());
        Assert.Equal(32, stored.Width); // al girar 90° horario el ancho y el alto se cambian
        Assert.Equal(48, stored.Height);
        var topRight = stored.GetPixel(32 - 8, 8); // el rojo (arriba-izq) pasa a arriba-der
        var topLeft = stored.GetPixel(8, 8);       // el azul (abajo-izq) pasa a arriba-izq
        Assert.True(topRight.Red > 180 && topRight.Blue < 90, $"Arriba-derecha debía ser roja y fue {topRight}.");
        Assert.True(topLeft.Blue > 180 && topLeft.Red < 90, $"Arriba-izquierda debía ser azul y fue {topLeft}.");
        Assert.False(api.Storage.Objects.Values.Single().AsSpan().IndexOf("Exif"u8) >= 0);
    }

    [Fact]
    public async Task IMG_04_the_stored_content_type_is_the_real_one_and_the_size_is_the_stored_size()
    {
        using var api = Create();
        await UploadOk(api.Client, Png());

        var key = api.Storage.Objects.Keys.Single();
        Assert.Equal("image/png", api.Storage.ContentTypes[key]);
        Assert.Equal(api.Storage.Objects[key].Length, Assert.Single(await api.Files()).Size);
    }

    [Fact]
    public async Task IMG_04_an_image_over_50_megapixels_is_rejected()
    {
        using var api = Create();
        var wide = Png(8000, 6500); // 52 megapíxeles, pero un PNG de un solo color pesa poco

        var response = await Upload(api.Client, wide, "gigante.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(response));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task ARC_05_if_the_storage_fails_the_upload_answers_with_a_fixed_code_and_no_row_is_left_behind()
    {
        using var api = Create();
        api.Storage.Fails = true;

        var response = await Upload(api.Client, Jpeg());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("ALMACENAMIENTO_NO_DISPONIBLE", await Code(response));
        Assert.Empty(await api.Files());

        // El cliente reintenta sin volver a llenar nada: cuando el almacenamiento vuelve, la misma petición funciona.
        api.Storage.Fails = false;
        Assert.Equal(HttpStatusCode.Created, (await Upload(api.Client, Jpeg())).StatusCode);
        Assert.Single(await api.Files());
    }

    [Fact]
    public async Task The_upload_has_the_general_public_limit()
    {
        using var api = Create(s => s["RateLimits:Public:PermitLimit"] = "2");

        Assert.Equal(HttpStatusCode.Created, (await Upload(api.Client, Jpeg())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Upload(api.Client, Jpeg())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Upload(api.Client, Jpeg())).StatusCode);
    }

    [Fact]
    public async Task IMG_05_a_photo_without_an_order_is_deleted_after_24_hours_but_not_before()
    {
        using var api = Create();
        await UploadOk(api.Client);
        await UploadOk(api.Client, Png());

        api.Factory.Clock.Advance(TimeSpan.FromHours(23));
        Assert.Equal(0, await Cleanup(api));
        Assert.Equal(2, api.Storage.Objects.Count);

        api.Factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, await Cleanup(api));
        Assert.Empty(api.Storage.Objects);
        Assert.Empty(await api.Files());
    }

    [Fact]
    public async Task IMG_05_a_photo_that_belongs_to_something_is_kept()
    {
        using var api = Create();
        var id = await UploadOk(api.Client);
        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
            (await db.Set<StoredFile>().FindAsync(id))!.LinkTo("Order", Guid.NewGuid());
            await db.SaveChangesAsync();
        }

        api.Factory.Clock.Advance(TimeSpan.FromDays(30));

        Assert.Equal(0, await Cleanup(api));
        Assert.Single(api.Storage.Objects);
        Assert.Single(await api.Files());
    }

    [Fact]
    public async Task IMG_05_if_the_storage_cannot_delete_the_row_stays_so_the_next_pass_tries_again()
    {
        using var api = Create();
        await UploadOk(api.Client);
        api.Factory.Clock.Advance(TimeSpan.FromHours(25));
        api.Storage.Fails = true;

        Assert.Equal(0, await Cleanup(api));
        Assert.Single(await api.Files());

        api.Storage.Fails = false;
        Assert.Equal(1, await Cleanup(api));
        Assert.Empty(await api.Files());
    }

    private static async Task<int> Cleanup(Api api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IFileService>().DeleteOrphansAsync(CancellationToken.None);
    }
}
