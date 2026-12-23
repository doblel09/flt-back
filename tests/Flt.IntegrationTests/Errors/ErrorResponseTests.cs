using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flt.IntegrationTests.Passwords;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Errors;

/// <summary>BOT-07: los errores se pueden explicar: código fijo y mensaje en español.</summary>
public class ErrorResponseTests
{
    private static async Task<JsonElement> Body(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task BOT_07_an_unexpected_failure_is_a_500_with_a_fixed_code_and_nothing_about_the_inside()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = new ApiFactory(configureServices: s => s.AddLogging(b => b.AddProvider(logs)));
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/test/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("ERROR_INTERNO", body.GetProperty("code").GetString());
        Assert.Equal("Algo salió mal de nuestro lado. Intenta de nuevo en unos minutos.", body.GetProperty("message").GetString());
        Assert.False(body.TryGetProperty("data", out _));
        Assert.DoesNotContain("detalle-interno-secreto", raw);
        Assert.DoesNotContain("InvalidOperationException", raw);
        Assert.DoesNotContain(" at ", raw);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        // El detalle sí queda en el registro del servidor.
        Assert.Contains(logs.Messages, m => m.Contains("detalle-interno-secreto"));
    }

    [Fact]
    public async Task BOT_07_a_body_that_does_not_pass_validation_is_a_400_with_a_fixed_code_and_the_fields()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/test/validate", new { name = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("SOLICITUD_INVALIDA", body.GetProperty("code").GetString());
        Assert.Equal("Revisa los datos enviados.", body.GetProperty("message").GetString());
        Assert.Equal<IEnumerable<string?>>(["Name"], body.GetProperty("data").GetProperty("fields").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("required", raw, StringComparison.OrdinalIgnoreCase); // sin mensajes en inglés del framework
        Assert.DoesNotContain("traceId", raw);
    }

    [Theory]
    [InlineData("{ esto no es json")]
    [InlineData("")]
    public async Task BOT_07_a_broken_or_missing_body_gets_the_same_answer(string raw)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.PostAsync("/test/validate", new StringContent(raw, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", (await Body(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task BOT_07_an_error_the_service_explains_keeps_its_status_code_message_and_data()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.PostAsync("/test/busy", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Body(response);
        Assert.Equal("HORA_NO_DISPONIBLE", body.GetProperty("code").GetString());
        Assert.Equal("Esa hora ya se ocupó. Elige otra.", body.GetProperty("message").GetString());
        var slots = body.GetProperty("data").GetProperty("alternativeSlots").EnumerateArray().Select(s => s.GetProperty("start").GetString()).ToArray();
        Assert.Equal<IEnumerable<string?>>(["2026-03-10T14:00:00Z", "2026-03-10T15:00:00Z"], slots);
    }

    [Theory]
    [InlineData("GET", "/v1/no-existe", HttpStatusCode.NotFound, "NO_ENCONTRADO")]
    [InlineData("DELETE", "/test/open", HttpStatusCode.MethodNotAllowed, "METODO_NO_PERMITIDO")]
    public async Task BOT_07_routes_that_do_not_exist_also_explain_themselves(string method, string url, HttpStatusCode status, string code)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(status, response.StatusCode);
        var body = await Body(response);
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task BOT_07_a_wrong_content_type_is_a_415_with_its_own_code()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.PostAsync("/test/validate", new StringContent("name=1", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("FORMATO_NO_SOPORTADO", (await Body(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Errors_that_already_had_their_own_body_are_left_as_they_were()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.GetAsync("/test/administrator"); // sin sesión

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("NO_AUTENTICADO", (await Body(response)).GetProperty("code").GetString());
    }
}
