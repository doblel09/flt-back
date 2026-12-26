using System.Net;
using System.Reflection;
using System.Text.Json;
using Flt.Application.Common;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// BOR-10: <c>GET /openapi/bot.json</c> describe solo las rutas <c>/v1/bot/…</c> del chatbot. Las rutas, los parámetros y los tipos salen de los controladores reales;
/// estas pruebas comprueban que el documento no se desalinea de ellos ni de los errores que la API devuelve de verdad.
/// </summary>
public class BotOpenApiTests : Notices.NoticeTestBase
{
    private static readonly string[] ExpectedRoutes =
    [
        "GET /v1/bot/available-days", "GET /v1/bot/catalog", "GET /v1/bot/pickup-points", "GET /v1/bot/ping",
        "POST /v1/bot/drafts/electronics", "POST /v1/bot/drafts/installation", "POST /v1/bot/drafts/repair", "POST /v1/bot/files",
    ];

    private static async Task<JsonElement> Document(OrdersApi api)
    {
        var response = await api.Client.GetAsync("/openapi/bot.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private static IEnumerable<(string Method, string Path, JsonElement Operation)> Operations(JsonElement document)
        => document.GetProperty("paths").EnumerateObject().SelectMany(p => p.Value.EnumerateObject().Select(m => (m.Name.ToUpperInvariant(), p.Name, m.Value)));

    private static JsonElement Operation(JsonElement document, string method, string path) => Operations(document).Single(o => o.Method == method && o.Path == path).Operation;

    private static string[] DocumentedCodes(JsonElement operation, int status)
        => operation.GetProperty("responses").GetProperty(status.ToString()).GetProperty("content").GetProperty("application/json").GetProperty("examples").EnumerateObject().Select(e => e.Name).ToArray();

    [Fact]
    public async Task BOR_10_the_document_is_public_valid_json_and_describes_only_the_chatbot_routes()
    {
        using var api = await CreateDrafts();

        var document = await Document(api);

        Assert.Equal("3.1.0", document.GetProperty("openapi").GetString());
        Assert.Equal(ExpectedRoutes, Operations(document).Select(o => $"{o.Method} {o.Path}").Order().ToArray());
        foreach (var (_, path, _) in Operations(document))
        {
            Assert.StartsWith("/v1/bot/", path);
            foreach (var forbidden in new[] { "/panel", "/v1/orders", "/v1/tracking", "/v1/drafts/", "/v1/repairs", "/v1/visits", "/v1/auth", "/v1/files" })
                Assert.DoesNotContain(forbidden, path);
        }

        var text = document.GetRawText();
        foreach (var forbidden in new[] { "/v1/panel", "/v1/tracking", "/v1/orders", "flt_bot_", "password", "contraseña" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BOR_10_the_routes_in_the_document_are_exactly_the_real_bot_routes_of_the_controllers()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);

        var real = api.Factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => (e.RoutePattern.RawText ?? "").TrimStart('/').StartsWith("v1/bot", StringComparison.OrdinalIgnoreCase))
            .Where(e => !(e.RoutePattern.RawText ?? "").EndsWith("/test-write")) // la ruta de pruebas de 027 no existe en producción
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => $"{m} /{e.RoutePattern.RawText!.TrimStart('/')}"))
            .Order().ToArray();

        Assert.Equal(real, Operations(document).Select(o => $"{o.Method} {o.Path}").Order().ToArray());
        Assert.Equal(ExpectedRoutes, real);
    }

    [Fact]
    public async Task BOR_10_every_operation_has_spanish_text_the_key_header_and_the_401_and_429_errors()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);

        Assert.Equal("ChatbotKey", document.GetProperty("security")[0].EnumerateObject().Single().Name);
        Assert.Equal("X-Api-Key", document.GetProperty("components").GetProperty("securitySchemes").GetProperty("ChatbotKey").GetProperty("name").GetString());
        foreach (var (method, path, op) in Operations(document))
        {
            var where = $"{method} {path}";
            Assert.False(string.IsNullOrWhiteSpace(op.GetProperty("summary").GetString()) || op.GetProperty("summary").GetString() == "Sin descripción", where);
            Assert.True(op.GetProperty("description").GetString()!.Length > 40 && !op.GetProperty("description").GetString()!.Contains("todavía no tiene texto"), where);
            Assert.Contains("CLAVE_INVALIDA", DocumentedCodes(op, 401));
            Assert.Contains("DEMASIADAS_SOLICITUDES", DocumentedCodes(op, 429));
            var header = op.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "X-Conversation-Id");
            Assert.Equal(method == "POST", header.GetProperty("required").GetBoolean()); // solo lo que escribe exige la conversación
            Assert.True(op.GetProperty("responses").EnumerateObject().Any(r => r.Name.StartsWith('2')), where);
        }
    }

    [Fact]
    public async Task BOR_10_every_documented_error_has_a_fixed_code_that_exists_and_a_message_in_spanish()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);
        var codes = typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Select(f => (string)f.GetRawConstantValue()!).ToHashSet();

        var seen = new HashSet<string>();
        foreach (var (method, path, op) in Operations(document))
            foreach (var response in op.GetProperty("responses").EnumerateObject().Where(r => !r.Name.StartsWith('2')))
                foreach (var example in response.Value.GetProperty("content").GetProperty("application/json").GetProperty("examples").EnumerateObject())
                {
                    var value = example.Value.GetProperty("value");
                    var code = value.GetProperty("code").GetString()!;
                    Assert.Equal(example.Name, code);
                    Assert.Contains(code, codes);
                    Assert.Matches("^[A-Z_]+$", code);
                    var message = value.GetProperty("message").GetString()!;
                    Assert.True(message.Length > 10 && message.Contains(' ') && char.IsUpper(message[0]), $"{method} {path} {code}: {message}");
                    seen.Add(code);
                }

        foreach (var code in new[] { "BORRADOR_CAMPO_NO_PERMITIDO", "BORRADOR_DATOS_PERSONALES", "BORRADOR_DIA_INVALIDO", "BORRADOR_FOTOS_INVALIDAS", "BORRADORES_ABIERTOS_MAXIMOS",
                     "BORRADOR_CODIGO_REPETIDO", "EXISTENCIA_INSUFICIENTE", "PRODUCTO_SIN_INSTALACION", "PUNTO_NO_ENCONTRADO", "PUNTO_INVALIDO", "SOLICITUD_INVALIDA", "CONVERSACION_REQUERIDA", "ARCHIVO_INVALIDO", "FOTOS_SIN_RECLAMAR_MAXIMAS" })
            Assert.Contains(code, seen);
    }

    [Fact]
    public async Task BOR_10_the_errors_the_api_really_returns_are_the_ones_the_document_lists_for_that_route()
    {
        using var api = await CreateDrafts(s => s["Drafts:MaxOpenPerConversation"] = "1");
        var key = await NewKey(api);
        var document = await Document(api);
        var intercom = await NewProduct(api, stock: 2);
        var repair = Operation(document, "POST", "/v1/bot/drafts/repair");
        var installation = Operation(document, "POST", "/v1/bot/drafts/installation");

        async Task Expect(HttpResponseMessage response, HttpStatusCode status, JsonElement operation)
        {
            Assert.Equal(status, response.StatusCode);
            var code = await ErrorCode(response);
            Assert.Contains(code, DocumentedCodes(operation, (int)status));
            Assert.False(string.IsNullOrWhiteSpace((await Json(response)).GetProperty("message").GetString()));
        }

        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e1", b => b["phone"] = "809 555 0100"), key), HttpStatusCode.BadRequest, repair);
        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e2", b => b["price"] = 1), key), HttpStatusCode.BadRequest, repair);
        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e3", b => b["symptoms"] = Array.Empty<string>()), key), HttpStatusCode.BadRequest, repair);
        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e4", b => b["requestedDate"] = Today.AddDays(30).ToString("yyyy-MM-dd")), key), HttpStatusCode.BadRequest, repair);
        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e5"), key, conversation: null), HttpStatusCode.BadRequest, repair);
        await Expect(await PostDraft(api, "installation", InstallationDraftBody([Item(intercom, 5)], "e6"), key), HttpStatusCode.BadRequest, installation);
        await Expect(await PostDraft(api, "installation", InstallationDraftBody([Item(Guid.NewGuid())], "e7"), key), HttpStatusCode.BadRequest, installation);
        await Expect(await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "e8"), null), HttpStatusCode.Unauthorized, installation);

        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "e9"), key);
        await Expect(await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "e10"), key), HttpStatusCode.TooManyRequests, installation);
        await Expect(await PostDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), "e9"), key), HttpStatusCode.Conflict, repair); // la misma clave de creación en otro tipo

        var point = Operation(document, "GET", "/v1/bot/available-days");
        await Expect(await Bot(api, HttpMethod.Get, "/v1/bot/available-days?area=repair", key), HttpStatusCode.BadRequest, point);
        await Expect(await Bot(api, HttpMethod.Get, "/v1/bot/available-days?area=electronics", key), HttpStatusCode.BadRequest, point);
        await Expect(await Bot(api, HttpMethod.Get, $"/v1/bot/available-days?area=electronics&pickupPointId={Guid.NewGuid()}", key), HttpStatusCode.BadRequest, point);
        await Expect(await Bot(api, HttpMethod.Get, "/v1/bot/catalog?area=nada", key), HttpStatusCode.BadRequest, Operation(document, "GET", "/v1/bot/catalog"));

        using var notImage = new MultipartFormDataContent { { new ByteArrayContent("esto no es una imagen"u8.ToArray()), "file", "foto.png" } };
        var upload = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/files") { Content = notImage };
        upload.Headers.Add("X-Api-Key", key);
        upload.Headers.Add("X-Conversation-Id", Conversation);
        await Expect(await api.Client.SendAsync(upload), HttpStatusCode.BadRequest, Operation(document, "POST", "/v1/bot/files"));

        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
        await Expect(await TryUploadBotPhoto(api, key), HttpStatusCode.TooManyRequests, Operation(document, "POST", "/v1/bot/files")); // la cuarta sin reclamar
    }

    [Fact]
    public async Task BOR_08_the_photo_route_documents_the_limit_of_three_unclaimed_photos_and_its_error()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);
        var operation = Operation(document, "POST", "/v1/bot/files");

        Assert.Contains("FOTOS_SIN_RECLAMAR_MAXIMAS", DocumentedCodes(operation, 429));
        var description = operation.GetProperty("description").GetString()!;
        Assert.Contains("3 fotos sin reclamar", description);
    }

    [Fact]
    public async Task BOR_10_the_examples_use_only_fields_the_real_types_have_and_the_request_schemas_have_no_personal_or_price_fields()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);

        foreach (var (method, path, op) in Operations(document))
        {
            foreach (var response in op.GetProperty("responses").EnumerateObject().Where(r => r.Name.StartsWith('2')))
            {
                var media = response.Value.GetProperty("content").GetProperty("application/json");
                var properties = Properties(media.GetProperty("schema"));
                var example = media.GetProperty("example");
                foreach (var item in example.ValueKind == JsonValueKind.Array ? example.EnumerateArray().ToArray() : [example])
                    foreach (var name in item.EnumerateObject().Select(p => p.Name))
                        Assert.True(properties.Contains(name), $"{method} {path}: el ejemplo de respuesta trae «{name}», que el DTO no tiene.");
            }

            if (!op.TryGetProperty("requestBody", out var body) || !body.GetProperty("content").TryGetProperty("application/json", out var json)) continue;
            var requestProperties = Properties(json.GetProperty("schema"));
            foreach (var name in json.GetProperty("example").EnumerateObject().Select(p => p.Name))
                Assert.True(requestProperties.Contains(name), $"{method} {path}: el ejemplo de la solicitud trae «{name}», que el DTO no tiene.");
            Assert.True(requestProperties.Contains("idempotencyKey"), path);
            foreach (var forbidden in new[] { "name", "phone", "email", "address", "price", "total", "status", "extra", "appointment" })
                Assert.DoesNotContain(forbidden, requestProperties);
        }
    }

    // --- AVI-09: el webhook saliente (028.6) --------------------------------------------------------------

    private static JsonElement OrderCompletedWebhook(JsonElement document) => document.GetProperty("webhooks").GetProperty("orderCompleted").GetProperty("post");

    [Fact]
    public async Task AVI_09_the_document_describes_the_outgoing_webhook_in_the_webhooks_section_and_not_as_a_route()
    {
        using var api = await CreateDrafts();

        var document = await Document(api);

        var webhook = OrderCompletedWebhook(document);
        Assert.Equal("3.1.0", document.GetProperty("openapi").GetString());
        Assert.False(string.IsNullOrWhiteSpace(webhook.GetProperty("summary").GetString()));
        Assert.Equal(["orderCompleted"], document.GetProperty("webhooks").EnumerateObject().Select(w => w.Name).ToArray());
        Assert.Empty(webhook.GetProperty("security").EnumerateArray()); // lo manda la API a n8n: no lleva la clave del chatbot
        Assert.DoesNotContain(Operations(document), o => o.Path.Contains("webhook", StringComparison.OrdinalIgnoreCase) || o.Path.Contains("notice", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AVI_09_the_webhook_body_has_exactly_the_fields_the_server_really_sends_and_none_of_them_personal()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);
        var body = OrderCompletedWebhook(document).GetProperty("requestBody").GetProperty("content").GetProperty("application/json");
        var real = JsonDocument.Parse(Flt.Domain.Notices.NoticePayload.Build(Guid.NewGuid(), Guid.NewGuid(), "0001", "abc", "Repair", DateTime.UtcNow, 1500m, DateTime.UtcNow)).RootElement;

        var schemaFields = body.GetProperty("schema").GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray();
        var exampleFields = body.GetProperty("example").EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Equal(real.EnumerateObject().Select(p => p.Name).Order().ToArray(), schemaFields.Order().ToArray());
        Assert.Equal(real.EnumerateObject().Select(p => p.Name).ToArray(), exampleFields);
        Assert.Equal(schemaFields.Order().ToArray(), body.GetProperty("schema").GetProperty("required").EnumerateArray().Select(r => r.GetString()!).Order().ToArray());
        Assert.False(body.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
        foreach (var forbidden in new[] { "name", "phone", "email", "address", "customer", "reference", "latitude", "longitude" })
            Assert.DoesNotContain(forbidden, schemaFields);
        Assert.Equal("order.completed", body.GetProperty("example").GetProperty("event").GetString());
        Assert.Equal(["date", "time"], body.GetProperty("schema").GetProperty("properties").GetProperty("appointment").GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task AVI_09_the_webhook_documents_the_three_headers_the_signature_the_tolerance_the_retries_and_the_answers()
    {
        using var api = await CreateDrafts();
        var document = await Document(api);
        var webhook = OrderCompletedWebhook(document);

        var headers = webhook.GetProperty("parameters").EnumerateArray().Where(p => p.GetProperty("in").GetString() == "header").ToDictionary(p => p.GetProperty("name").GetString()!, p => p);
        Assert.Equal(["X-Flt-Notice-Id", "X-Flt-Signature", "X-Flt-Timestamp"], headers.Keys.Order().ToArray());
        Assert.All(headers.Values, h => Assert.True(h.GetProperty("required").GetBoolean()));

        var text = webhook.GetProperty("description").GetString()! + " " + string.Join(" ", headers.Values.Select(h => h.GetProperty("description").GetString()));
        foreach (var expected in new[] { "HMAC-SHA256", "sha256=", "{timestamp}.{cuerpo}", "5 minutos", "noticeId", "reintent", "6 horas", "2xx", "Notices__SigningSecret" })
            Assert.Contains(expected, text);
        Assert.Contains("200", webhook.GetProperty("responses").EnumerateObject().Select(r => r.Name));
        Assert.Contains("default", webhook.GetProperty("responses").EnumerateObject().Select(r => r.Name));
    }

    [Fact]
    public async Task AVI_09_the_webhook_never_shows_a_real_address_or_a_secret()
    {
        using var api = await CreateNotices(configure: s => s["Notices:SigningSecret"] = Secret);

        var text = (await Document(api)).GetProperty("webhooks").GetRawText();

        foreach (var forbidden in new[] { WebhookUrl, "n8n.example.test", Secret, "flt_bot_", "/v1/panel" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> Properties(JsonElement schema)
    {
        if (schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("items", out var items)) return Properties(items);
        return schema.TryGetProperty("properties", out var properties) ? properties.EnumerateObject().Select(p => p.Name).ToHashSet() : [];
    }

    [Fact]
    public async Task BOR_10_the_document_does_not_open_any_panel_route_and_the_chatbot_key_does_not_open_the_document_differently()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        // Es el mismo documento con o sin sesión y con o sin clave: nada de él depende de quién lo pida.
        var anonymous = await (await api.Client.GetAsync("/openapi/bot.json")).Content.ReadAsStringAsync();
        var asAdministrator = await (await api.Client.SendAsync(Request(HttpMethod.Get, "/openapi/bot.json", "Administrator"))).Content.ReadAsStringAsync();
        var withKey = await (await Bot(api, HttpMethod.Get, "/openapi/bot.json", key)).Content.ReadAsStringAsync();

        Assert.Equal(anonymous, asAdministrator);
        Assert.Equal(anonymous, withKey);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync("/openapi/panel.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}
