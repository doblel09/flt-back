using System.Net;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Chatbot;

/// <summary>BOT-02 y BOT-08: lo que abre la clave del chatbot y lo que nunca abre.</summary>
public class ChatbotKeyAuthenticationTests : ChatbotTestBase
{
    [Fact]
    public async Task BOT_02_ping_with_a_valid_key_answers_the_key_name_and_the_time_and_nothing_else()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client, "n8n producción");

        using var response = await Ping(client, secret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("n8n producción", body.GetProperty("name").GetString());
        Assert.Equal(factory.Clock.UtcNow, body.GetProperty("time").GetDateTimeOffset());
        Assert.Equal(2, body.EnumerateObject().Count());
    }

    [Fact]
    public async Task BOT_02_without_a_key_with_an_invented_key_or_with_one_letter_changed_the_answer_is_the_same_401()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        var answers = new List<(HttpStatusCode Status, string Body)>();
        foreach (var key in new string?[] { null, "flt_bot_inventada-inventada-inventada-inventada", ChangeOneLetter(secret), "", secret + "x", secret.ToUpperInvariant() })
        {
            using var response = await Ping(client, key);
            answers.Add((response.StatusCode, await response.Content.ReadAsStringAsync()));
        }

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Unauthorized, a.Status));
        Assert.Single(answers.Select(a => a.Body).Distinct());
        Assert.Contains("CLAVE_INVALIDA", answers[0].Body);
        Assert.DoesNotContain(secret, answers[0].Body);
    }

    [Fact]
    public async Task BOT_02_revoking_cuts_the_chatbot_on_the_next_request_without_touching_the_web_or_the_panel_or_the_other_key()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var old = await CreateKey(client, "vieja");
        var current = await CreateKey(client, "nueva");
        Assert.Equal(HttpStatusCode.OK, (await Ping(client, old)).StatusCode);

        using var revoke = await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{await KeyId(factory, old)}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        using var cut = await Ping(client, old);
        Assert.Equal(HttpStatusCode.Unauthorized, cut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Ping(client, current)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/test/open")).StatusCode); // la web
        using var panel = await AsAdmin(client, HttpMethod.Get, "/test/administrator"); // el panel
        Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
        using var list = await AsAdmin(client, HttpMethod.Get, Keys);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Theory]
    [InlineData("/test/administrator")]
    [InlineData("/test/intercom")]
    [InlineData("/test/electronics")]
    [InlineData("/v1/panel/api-keys")]
    [InlineData("/v1/panel/users")]
    [InlineData("/v1/panel/brands")]
    [InlineData("/v1/panel/rates")]
    [InlineData("/v1/panel/business")]
    [InlineData("/v1/panel/appointments")]
    [InlineData("/v1/panel/orders")]
    [InlineData("/v1/panel/invoices")]
    [InlineData("/v1/auth/session")]
    public async Task BOT_02_the_key_never_opens_the_panel_nor_the_routes_that_need_an_account(string url)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);

        using var response = await Bot(client, HttpMethod.Get, url, secret);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task BOT_02_a_panel_session_cannot_use_the_bot_routes_either()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.SendAsync(Request(HttpMethod.Get, "/v1/bot/ping", "Administrator", AdminId));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task BOT_02_every_bot_route_requires_the_ChatbotKey_scheme_and_no_other_route_accepts_it()
    {
        using var factory = new ApiFactory();
        _ = factory.CreateClient();
        var endpoints = factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();

        bool IsBot(RouteEndpoint e) => (e.RoutePattern.RawText ?? "").TrimStart('/').StartsWith("v1/bot", StringComparison.OrdinalIgnoreCase);
        var bot = endpoints.Where(IsBot).ToList();

        Assert.Contains(bot, e => e.RoutePattern.RawText!.EndsWith("/ping")); // la prueba no puede quedar vacía
        Assert.Contains(bot, e => e.RoutePattern.RawText!.EndsWith("/test-write"));
        foreach (var e in bot)
        {
            var authorize = e.Metadata.GetOrderedMetadata<IAuthorizeData>().ToList();
            Assert.True(authorize.Any(a => a.AuthenticationSchemes == "ChatbotKey" && a.Policy == "ChatbotOnly"), $"{e.RoutePattern.RawText} no exige ChatbotKey.");
            Assert.DoesNotContain(authorize, a => !string.IsNullOrEmpty(a.Roles));
            Assert.Empty(e.Metadata.GetOrderedMetadata<IAllowAnonymous>());
            Assert.Contains(e.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>(), r => r.PolicyName == "Chatbot");
        }

        foreach (var e in endpoints.Where(e => !IsBot(e)))
        {
            var authorize = e.Metadata.GetOrderedMetadata<IAuthorizeData>().ToList();
            Assert.DoesNotContain(authorize, a => (a.AuthenticationSchemes ?? "").Contains("ChatbotKey") || a.Policy == "ChatbotOnly");
        }
    }

    [Fact]
    public async Task BOT_08_the_chatbot_has_no_route_to_read_or_cancel_existing_orders()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);
        _ = client;

        var actions = factory.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>();
        var botTemplates = actions.Select(a => a.AttributeRouteInfo?.Template ?? "").Where(t => t.StartsWith("v1/bot", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(botTemplates);
        Assert.DoesNotContain(botTemplates, t => t.Contains("order", StringComparison.OrdinalIgnoreCase) || t.Contains("track", StringComparison.OrdinalIgnoreCase));

        foreach (var url in new[] { $"/v1/bot/orders/{Guid.NewGuid()}", "/v1/bot/orders/0001", "/v1/bot/orders", $"/v1/orders/{Guid.NewGuid()}", $"/v1/panel/orders/{Guid.NewGuid()}" })
        {
            using var response = await Bot(client, HttpMethod.Get, url, secret);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        }
    }
}
