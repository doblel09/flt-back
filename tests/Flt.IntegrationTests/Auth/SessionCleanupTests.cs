using System.Net;
using Flt.Domain;
using Flt.Api.Auth;
using Flt.Infrastructure.Identity;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Auth;

/// <summary>USR-01: las sesiones vencidas o revocadas hace tiempo se borran solas.</summary>
public class SessionCleanupTests
{
    private static async Task<Guid> SeedAsync(AuthApp app)
    {
        var userId = (await app.FindUserAsync(app.Technician)).Id;
        var now = app.Clock.UtcNow;
        var lifetime = TimeSpan.FromDays(7);

        var expired = Session.Start(userId, "h-expired", now.AddDays(-10), lifetime);
        var revokedLongAgo = Session.Start(userId, "h-revoked-old", now.AddHours(-3), lifetime);
        revokedLongAgo.Revoke(now.AddDays(-2));
        var revokedRecently = Session.Start(userId, "h-revoked-new", now.AddHours(-3), lifetime);
        revokedRecently.Revoke(now.AddHours(-1));
        var valid = Session.Start(userId, "h-valid", now.AddHours(-3), lifetime);

        await app.WithDbAsync(async db =>
        {
            db.Sessions.AddRange(expired, revokedLongAgo, revokedRecently, valid);
            await db.SaveChangesAsync();
            return 0;
        });
        return userId;
    }

    private static Task<List<string>> HashesAsync(AuthApp app)
        => app.WithDbAsync(db => db.Sessions.AsNoTracking().Select(s => s.RefreshTokenHash).OrderBy(h => h).ToListAsync());

    private static async Task<int> PurgeAsync(AuthApp app)
    {
        using var scope = app.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SessionCleaner>().PurgeAsync();
    }

    [Fact]
    public async Task It_deletes_the_expired_and_the_long_revoked_and_keeps_the_rest()
    {
        using var app = await AuthApp.StartAsync();
        await SeedAsync(app);

        var deleted = await PurgeAsync(app);

        Assert.Equal(2, deleted);
        Assert.Equal(["h-revoked-new", "h-valid"], await HashesAsync(app));
    }

    [Fact]
    public async Task Running_it_twice_in_a_row_deletes_nothing_the_second_time_and_does_not_fail()
    {
        using var app = await AuthApp.StartAsync();
        await SeedAsync(app);
        await PurgeAsync(app);

        Assert.Equal(0, await PurgeAsync(app));
        Assert.Equal(2, (await HashesAsync(app)).Count);
    }

    [Fact]
    public async Task A_recently_revoked_session_is_deleted_once_the_retention_day_passes()
    {
        using var app = await AuthApp.StartAsync();
        await SeedAsync(app);
        await PurgeAsync(app);

        app.Clock.Advance(TimeSpan.FromHours(23)); // se revocó hace 1 hora: con 23 más se cumple el día de retención

        Assert.Equal(1, await PurgeAsync(app));
        Assert.Equal(["h-valid"], await HashesAsync(app));
    }

    [Fact]
    public async Task A_deleted_session_answers_like_a_revoked_one()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        app.Clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(1, await PurgeAsync(app));

        var response = await client.PostAsync("/v1/auth/refresh");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task A_live_session_survives_the_cleanup_and_keeps_working()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);

        Assert.Equal(0, await PurgeAsync(app));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task The_background_task_runs_by_itself_when_the_api_starts()
    {
        using var factory = new ApiFactory(
            configure: s => s["Auth:SessionCleanup:Enabled"] = "true",
            useTestAuthentication: false,
            seedIdentity: (db, clock) =>
            {
                var user = new User { Id = Guid.NewGuid(), UserName = "tarea@flt.example", Email = "tarea@flt.example", Name = "Tarea", Role = Role.Technician };
                db.Users.Add(user);
                db.Sessions.Add(Session.Start(user.Id, "h-expired", clock.UtcNow.AddDays(-10), TimeSpan.FromDays(7)));
                db.Sessions.Add(Session.Start(user.Id, "h-valid", clock.UtcNow, TimeSpan.FromDays(7)));
            });

        using var client = factory.CreateClient(); // arranca el host y, con él, la tarea

        var remaining = new List<string>();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            using var scope = factory.Services.CreateScope();
            remaining = await scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>().Sessions
                .AsNoTracking().Select(s => s.RefreshTokenHash).ToListAsync();
            if (remaining.Count == 1) break;
            await Task.Delay(100);
        }
        Assert.Equal(["h-valid"], remaining);
    }

    [Fact]
    public async Task The_background_task_is_not_registered_when_it_is_turned_off()
    {
        using var app = await AuthApp.StartAsync();

        Assert.DoesNotContain(app.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), s => s is SessionCleanupService);
    }
}
