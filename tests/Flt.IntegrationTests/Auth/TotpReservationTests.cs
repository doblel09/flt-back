using Flt.Infrastructure.Identity;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Auth;

/// <summary>
/// USR-01: gastar un intervalo TOTP es una sola sentencia condicionada en la base. Esta prueba fija esa condición
/// (que es lo que hace segura la carrera entre dos peticiones); la de PostgreSQL comprueba el flujo completo.
/// </summary>
public class TotpReservationTests
{
    private static async Task<bool> ReserveAsync(AuthApp app, Guid userId, long step)
    {
        using var scope = app.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserAuthenticator>()
            .TryReserveStepAsync(userId, step, enableSecondStep: false, CancellationToken.None);
    }

    [Fact]
    public async Task Only_a_step_later_than_the_last_used_one_can_be_reserved()
    {
        using var app = await AuthApp.StartAsync();
        var id = (await app.FindUserAsync(app.Technician)).Id;

        Assert.True(await ReserveAsync(app, id, 100));
        Assert.False(await ReserveAsync(app, id, 100)); // el mismo intervalo
        Assert.False(await ReserveAsync(app, id, 99));  // uno anterior
        Assert.True(await ReserveAsync(app, id, 101));  // uno posterior
        Assert.Equal(101, (await app.FindUserAsync(app.Technician)).LastTotpStep);
    }

    [Fact]
    public async Task Reserving_can_also_turn_the_second_step_on_and_clears_the_failures()
    {
        using var app = await AuthApp.StartAsync();
        var id = (await app.FindUserAsync(app.Technician)).Id;
        await app.UpdateUserAsync(app.Technician, u => u.AccessFailedCount = 3);

        using var scope = app.Factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<UserAuthenticator>()
            .TryReserveStepAsync(id, 7, enableSecondStep: true, CancellationToken.None));

        var user = await app.FindUserAsync(app.Technician);
        Assert.True(user.TwoFactorEnabled);
        Assert.Equal(0, user.AccessFailedCount);
    }
}
