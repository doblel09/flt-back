using System.Net;
using Flt.IntegrationTests.Passwords;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Chatbot;

/// <summary>LIM-01 y LIM-04 del chatbot (027): el límite sale de la clave y la conversación, nunca de una cabecera libre.</summary>
public class ChatbotRateLimitTests : ChatbotTestBase
{
    private static ApiFactory Factory(Dictionary<string, string?>? settings = null, CapturingLoggerProvider? logs = null)
        => new(configure: s =>
        {
            if (settings is null) return;
            foreach (var (key, value) in settings) s[key] = value;
        }, configureServices: logs is null ? null : services => services.AddLogging(b => b.AddProvider(logs)));

    [Fact]
    public async Task LIM_01_two_conversations_with_the_same_key_have_their_own_counter()
    {
        using var factory = Factory(new() { ["RateLimits:Chatbot:PermitLimit"] = "2" });
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        Assert.Equal(HttpStatusCode.OK, (await Ping(client, secret, "conversacion-a", "192.0.2.10")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Ping(client, secret, "conversacion-a", "192.0.2.10")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Ping(client, secret, "conversacion-a", "192.0.2.10")).StatusCode);

        // Misma clave, misma dirección: otra conversación sigue.
        Assert.Equal(HttpStatusCode.OK, (await Ping(client, secret, "conversacion-b", "192.0.2.10")).StatusCode);
    }

    [Fact]
    public async Task LIM_01_the_same_conversation_id_under_another_key_is_another_counter()
    {
        using var factory = Factory(new() { ["RateLimits:Chatbot:PermitLimit"] = "1" });
        var client = factory.CreateClient();
        var first = await CreateKey(client, "una");
        var second = await CreateKey(client, "otra");

        Assert.Equal(HttpStatusCode.OK, (await Ping(client, first, "conv")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Ping(client, first, "conv")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Ping(client, second, "conv")).StatusCode);
    }

    [Fact]
    public async Task LIM_01_a_conversation_id_without_a_valid_key_is_ignored_and_the_request_counts_as_the_visitor()
    {
        using var factory = Factory(new() { ["RateLimits:Chatbot:PermitLimit"] = "2" });
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        // Sin clave, con clave inventada y con una letra cambiada: cada conversación declarada distinta no sirve de nada.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ping(client, null, "c1", "198.51.100.7")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ping(client, "flt_bot_inventada", "c2", "198.51.100.7")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Ping(client, ChangeOneLetter(secret), "c3", "198.51.100.7")).StatusCode);

        // Otro visitante no se ve afectado.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ping(client, null, "c1", "198.51.100.8")).StatusCode);
    }

    [Fact]
    public async Task LIM_01_a_bad_key_is_counted_with_the_general_limit_of_the_visitor_so_it_cannot_be_guessed()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "2" });
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Ping(client, "flt_bot_a", ip: "198.51.100.9")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Ping(client, "flt_bot_b", ip: "198.51.100.9")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Ping(client, "flt_bot_c", ip: "198.51.100.9")).StatusCode);
    }

    [Fact]
    public async Task LIM_01_a_route_that_writes_needs_a_valid_conversation_id()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);
        Task<HttpResponseMessage> Write(string? key, string? conversation) => Bot(client, HttpMethod.Post, "/v1/bot/test-write", key, conversation);

        using var missing = await Write(secret, null);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("CONVERSACION_REQUERIDA", await Code(missing));

        foreach (var invalid in new[] { "", "   ", "con espacios", "con/barra", "ñandú", new string('a', 101), "a;b" })
        {
            using var response = await Write(secret, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("CONVERSACION_REQUERIDA", await Code(response));
        }

        foreach (var valid in new[] { "a", "Conv_1-b", new string('x', 100), "12345" })
            Assert.Equal(HttpStatusCode.OK, (await Write(secret, valid)).StatusCode);
    }

    [Fact]
    public async Task LIM_01_the_conversation_id_is_only_read_when_the_key_is_valid_so_without_it_the_answer_is_401_not_400()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        using var withoutKey = await Bot(client, HttpMethod.Post, "/v1/bot/test-write", null);
        using var badKey = await Bot(client, HttpMethod.Post, "/v1/bot/test-write", ChangeOneLetter(secret));

        Assert.Equal(HttpStatusCode.Unauthorized, withoutKey.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, badKey.StatusCode);
    }

    [Fact]
    public async Task LIM_01_reading_routes_do_not_need_a_conversation_id()
    {
        using var factory = Factory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await Ping(client, await CreateKey(client))).StatusCode);
    }

    [Fact]
    public async Task LIM_04_the_total_per_key_is_limited_with_a_wait_time_and_other_keys_keep_going()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = Factory(new() { ["RateLimits:ChatbotKey:PermitLimit"] = "3" }, logs);
        var client = factory.CreateClient();
        var first = await CreateKey(client, "una");
        var second = await CreateKey(client, "otra");

        // Cuatro conversaciones distintas: ninguna pasa su propio límite, pero la clave sí pasa el total.
        foreach (var conversation in new[] { "a", "b", "c" })
            Assert.Equal(HttpStatusCode.OK, (await Ping(client, first, conversation)).StatusCode);
        using var blocked = await Ping(client, first, "d");

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var retryAfter = int.Parse(blocked.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 1, 60);
        Assert.Equal("DEMASIADAS_SOLICITUDES", await Code(blocked));
        Assert.Equal(retryAfter, (await Json(blocked)).GetProperty("data").GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await Ping(client, second, "a")).StatusCode);

        var keyId = await KeyId(factory, first);
        Assert.Contains(logs.Messages, m => m.Contains("límite") && m.Contains("ChatbotKey") && m.Contains("clave") && m.Contains(keyId.ToString()));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(first));
    }

    [Fact]
    public async Task LIM_04_a_blocked_conversation_is_logged_by_key_and_conversation_without_the_secret()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = Factory(new() { ["RateLimits:Chatbot:PermitLimit"] = "1" }, logs);
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        await Ping(client, secret, "conv-1");
        await Ping(client, secret, "conv-1");

        var keyId = await KeyId(factory, secret);
        Assert.Contains(logs.Messages, m => m.Contains("límite") && m.Contains("Chatbot") && m.Contains("conversación") && m.Contains(keyId.ToString()) && m.Contains("conv-1"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(secret));
    }

    [Fact]
    public async Task LIM_01_the_key_is_not_confused_with_an_account_or_a_visitor_of_the_general_limits()
    {
        using var factory = Factory(new() { ["RateLimits:Panel:PermitLimit"] = "1", ["RateLimits:Public:PermitLimit"] = "1" });
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.OK, (await Ping(client, secret, "conv", "198.51.100.20")).StatusCode);
    }

    [Fact]
    public async Task BOT_02_the_last_use_is_saved_at_most_once_a_minute()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);
        var start = factory.Clock.UtcNow;
        Assert.Null((await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).LastUsedAtUtc);

        await Ping(client, secret);
        Assert.Equal(start, (await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).LastUsedAtUtc);

        factory.Clock.Advance(TimeSpan.FromSeconds(30));
        await Ping(client, secret);
        Assert.Equal(start, (await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).LastUsedAtUtc); // no se vuelve a escribir

        factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await Ping(client, secret);
        Assert.Equal(start.AddSeconds(61), (await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).LastUsedAtUtc);
    }

    [Fact]
    public async Task BOT_02_a_refused_key_does_not_record_a_use()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        await Ping(client, ChangeOneLetter(secret));

        Assert.Null((await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).LastUsedAtUtc);
    }

    [Theory]
    [InlineData("/v1/repairs")]
    [InlineData("/v1/orders/equipment")]
    [InlineData("/v1/orders/store")]
    public async Task BOT_09_the_chatbot_header_on_the_public_order_routes_does_not_change_their_limit(string url)
    {
        // El límite de las órdenes públicas es el de órdenes por visitante; la cabecera no lo cambia ni lo pasa al del chatbot.
        using var factory = Factory(new() { ["RateLimits:Orders:PermitLimit"] = "2", ["RateLimits:Chatbot:PermitLimit"] = "1" });
        var client = factory.CreateClient();

        async Task<HttpStatusCode> Post(string conversation)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = System.Net.Http.Json.JsonContent.Create(new { }) };
            request.Headers.Add("X-Chatbot-Client", conversation);
            request.Headers.Add("X-Conversation-Id", conversation);
            request.Headers.Add(TestRemoteAddressFilter.Header, "203.0.113.60");
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await Post("a")); // el cuerpo vacío no vale, pero pasó el límite
        Assert.Equal(HttpStatusCode.BadRequest, await Post("b")); // otra «conversación» no abre otro contador ni usa el del chatbot
        Assert.Equal(HttpStatusCode.TooManyRequests, await Post("c")); // el de órdenes, por visitante
    }
}
