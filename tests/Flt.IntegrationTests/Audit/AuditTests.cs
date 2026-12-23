using System.Net;
using Flt.Application.Audit;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Audit;

/// <summary>SEG-03: los cambios quedan registrados: quién, qué y cuándo.</summary>
public class AuditTests
{
    private static HttpRequestMessage ChangeRate(Guid user, string url = "/test/rate")
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url);
        request.Headers.Add(TestAuthHandler.RoleHeader, "Administrator");
        request.Headers.Add(TestAuthHandler.UserHeader, user.ToString());
        return request;
    }

    private static async Task<List<AuditEntry>> Entries(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().AuditEntries.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task SEG_03_changing_the_rate_per_kilometer_keeps_user_old_value_new_value_and_date()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var admin = Guid.NewGuid();
        factory.Clock.Set(new DateTimeOffset(2026, 3, 10, 15, 30, 0, TimeSpan.Zero));

        using var response = await client.SendAsync(ChangeRate(admin));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(await Entries(factory));
        Assert.Equal("DistanceRate", entry.EntityType);
        Assert.Equal("rate-1", entry.EntityId);
        Assert.Equal("Updated", entry.Action);
        Assert.Equal("12.50", entry.OldValue);
        Assert.Equal("15.00", entry.NewValue);
        Assert.Equal(admin, entry.UserId);
        Assert.Equal(new DateTimeOffset(2026, 3, 10, 15, 30, 0, TimeSpan.Zero), entry.CreatedAt);
    }

    [Fact]
    public async Task SEG_03_every_change_adds_a_line_and_none_is_replaced()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        await client.SendAsync(ChangeRate(Guid.NewGuid()));
        await client.SendAsync(ChangeRate(Guid.NewGuid()));

        Assert.Equal(2, (await Entries(factory)).Count);
    }

    [Fact]
    public async Task SEG_03_a_change_that_fails_leaves_nothing_in_the_history()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var response = await client.SendAsync(ChangeRate(Guid.NewGuid(), "/test/rate-fails"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await Entries(factory));
    }

    [Fact]
    public async Task SEG_03_without_a_session_the_system_is_the_author()
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();

        scope.ServiceProvider.GetRequiredService<IAuditService>().Record("Invoice", "42", "Created", null, "total 1200.00");
        await db.SaveChangesAsync();

        var entry = Assert.Single(await Entries(factory));
        Assert.Null(entry.UserId);
        Assert.Null(entry.OldValue);
        Assert.Equal(factory.Clock.UtcNow, entry.CreatedAt);
    }

    [Fact]
    public async Task SEG_03_the_history_can_be_asked_by_entity()
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditService>();
        audit.Record("Invoice", "42", "Created", null, "a");
        audit.Record("Invoice", "42", "Paid", "a", "b");
        audit.Record("Invoice", "43", "Created", null, "c");
        await scope.ServiceProvider.GetRequiredService<FltDbContext>().SaveChangesAsync();

        using var read = factory.Services.CreateScope();
        var history = await read.ServiceProvider.GetRequiredService<FltDbContext>().AuditEntries
            .Where(e => e.EntityType == "Invoice" && e.EntityId == "42").OrderBy(e => e.CreatedAt).ToListAsync();

        Assert.Equal(2, history.Count);
    }
}
