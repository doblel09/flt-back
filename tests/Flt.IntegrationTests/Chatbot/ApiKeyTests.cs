using System.Net;
using Flt.Domain;
using Flt.Domain.Chatbot;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Chatbot;

/// <summary>BOT-10: el administrador crea, ve y anula la clave del chatbot; la clave completa se ve una sola vez.</summary>
public class ApiKeyTests : ChatbotTestBase
{
    [Fact]
    public async Task BOT_10_the_administrator_creates_a_key_and_sees_the_secret_once_while_the_database_keeps_only_the_hash()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await AsAdmin(client, HttpMethod.Post, Keys, new { name = "  n8n   producción " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        var secret = body.GetProperty("secret").GetString()!;
        Assert.StartsWith("flt_bot_", secret);
        Assert.Equal("n8n producción", body.GetProperty("name").GetString());
        Assert.Equal(secret[..12], body.GetProperty("prefix").GetString());
        Assert.True(body.GetProperty("isActive").GetBoolean());

        var stored = await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync());
        Assert.Equal(ApiKey.ComputeHash(secret), stored.KeyHash);
        Assert.Equal(AdminId, stored.CreatedByUserId);
        Assert.DoesNotContain(secret, stored.KeyHash + stored.Prefix + stored.Name);
        Assert.Equal(factory.Clock.UtcNow, stored.CreatedAtUtc);
    }

    [Fact]
    public async Task BOT_10_listing_never_returns_the_secret_or_the_hash_only_the_start()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client, "n8n");

        using var response = await AsAdmin(client, HttpMethod.Get, Keys);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secret, raw);
        Assert.DoesNotContain(ApiKey.ComputeHash(secret), raw);
        Assert.DoesNotContain("secret", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", raw, StringComparison.OrdinalIgnoreCase);
        var item = (await Json(response)).EnumerateArray().Single();
        Assert.Equal("n8n", item.GetProperty("name").GetString());
        Assert.Equal(secret[..12], item.GetProperty("prefix").GetString());
        Assert.True(item.GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKindNull, item.GetProperty("lastUsedAtUtc").ValueKind.ToString());
    }

    private const string JsonValueKindNull = "Null";

    [Fact]
    public async Task BOT_10_a_third_active_key_is_refused_with_a_fixed_code_until_one_is_revoked()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await CreateKey(client, "primera");
        await CreateKey(client, "segunda");

        using var third = await AsAdmin(client, HttpMethod.Post, Keys, new { name = "tercera" });

        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        Assert.Equal("CLAVES_ACTIVAS_MAXIMAS", await Code(third));
        Assert.Contains("2 claves activas", (await Json(third)).GetProperty("message").GetString());
        Assert.Equal(2, await Read(factory, db => db.ApiKeys.CountAsync()));

        var first = await Read(factory, db => db.ApiKeys.AsNoTracking().FirstAsync(k => k.Name == "primera"));
        using var revoke = await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{first.Id}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        using var again = await AsAdmin(client, HttpMethod.Post, Keys, new { name = "tercera" });
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("0123456789012345678901234567890123456789012345678901")] // 52
    public async Task BOT_10_an_empty_or_too_long_name_is_a_400_that_points_at_the_field(string? name)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await AsAdmin(client, HttpMethod.Post, Keys, new { name });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CLAVE_NOMBRE_INVALIDO", await Code(response));
        Assert.Equal(["name"], await Fields(response));
        Assert.Empty(await Read(factory, db => db.ApiKeys.ToListAsync()));
    }

    [Fact]
    public async Task BOT_10_a_name_of_exactly_fifty_letters_is_accepted()
    {
        using var factory = new ApiFactory();
        using var response = await AsAdmin(factory.CreateClient(), HttpMethod.Post, Keys, new { name = new string('a', 50) });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("Technician")]
    [InlineData("Salesperson")]
    public async Task BOT_10_the_technician_and_the_salesperson_cannot_create_list_or_revoke(string role)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);
        var id = await KeyId(factory, secret);

        foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
                 { (HttpMethod.Get, Keys, null), (HttpMethod.Post, Keys, new { name = "otra" }), (HttpMethod.Delete, $"{Keys}/{id}", null) })
        {
            using var response = await client.SendAsync(Request(method, url, role, Guid.NewGuid(), body));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.True((await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).IsActive);
    }

    [Fact]
    public async Task BOT_10_without_a_session_creating_listing_or_revoking_is_a_401()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        foreach (var (method, url) in new[] { (HttpMethod.Get, Keys), (HttpMethod.Post, Keys), (HttpMethod.Delete, $"{Keys}/{Guid.NewGuid()}") })
        {
            using var response = await client.SendAsync(Request(method, url, body: method == HttpMethod.Post ? new { name = "x" } : null));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task BOT_10_the_chatbot_key_itself_cannot_create_or_revoke_keys()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client);
        var id = await KeyId(factory, secret);

        foreach (var (method, url) in new[] { (HttpMethod.Get, Keys), (HttpMethod.Post, Keys), (HttpMethod.Delete, $"{Keys}/{id}") })
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Add("X-Api-Key", secret);
            if (method == HttpMethod.Post) request.Content = System.Net.Http.Json.JsonContent.Create(new { name = "otra" });
            using var response = await client.SendAsync(request);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        }

        Assert.Single(await Read(factory, db => db.ApiKeys.ToListAsync()));
        Assert.True((await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync())).IsActive);
    }

    [Fact]
    public async Task BOT_10_creating_and_revoking_are_in_the_history_without_the_key()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var secret = await CreateKey(client, "n8n");
        var id = await KeyId(factory, secret);
        factory.Clock.Advance(TimeSpan.FromHours(2));

        using var revoke = await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{id}");

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        var entries = await Read(factory, db => db.AuditEntries.AsNoTracking().Where(a => a.EntityType == "ApiKey").OrderBy(a => a.CreatedAt).ToListAsync());
        Assert.Equal(["Created", "Revoked"], entries.Select(e => e.Action));
        Assert.All(entries, e =>
        {
            Assert.Equal(id.ToString(), e.EntityId);
            Assert.Equal(AdminId, e.UserId);
            Assert.DoesNotContain(secret, $"{e.OldValue}{e.NewValue}");
            Assert.DoesNotContain(ApiKey.ComputeHash(secret), $"{e.OldValue}{e.NewValue}");
        });
        Assert.Contains("n8n", entries[0].NewValue);
        Assert.Equal(factory.Clock.UtcNow, entries[1].CreatedAt);
        var stored = await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync());
        Assert.False(stored.IsActive);
        Assert.Equal(AdminId, stored.RevokedByUserId);
        Assert.Equal(factory.Clock.UtcNow, stored.RevokedAtUtc);
    }

    [Fact]
    public async Task BOT_10_revoking_twice_is_a_204_and_leaves_a_single_history_line()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await KeyId(factory, await CreateKey(client));

        using var first = await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{id}");
        using var second = await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{id}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(1, await Read(factory, db => db.AuditEntries.CountAsync(a => a.Action == "Revoked")));
    }

    [Fact]
    public async Task BOT_10_revoking_a_key_that_does_not_exist_is_a_404()
    {
        using var factory = new ApiFactory();

        using var response = await AsAdmin(factory.CreateClient(), HttpMethod.Delete, $"{Keys}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("CLAVE_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task BOT_10_the_list_shows_revoked_keys_as_inactive_after_the_active_ones()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var old = await CreateKey(client, "vieja");
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await CreateKey(client, "nueva");
        await AsAdmin(client, HttpMethod.Delete, $"{Keys}/{await KeyId(factory, old)}");

        var list = (await Json(await AsAdmin(client, HttpMethod.Get, Keys))).EnumerateArray().ToList();

        Assert.Equal(["nueva", "vieja"], list.Select(k => k.GetProperty("name").GetString()));
        Assert.Equal([true, false], list.Select(k => k.GetProperty("isActive").GetBoolean()));
        Assert.NotEqual("Null", list[1].GetProperty("revokedAtUtc").ValueKind.ToString());
    }
}
