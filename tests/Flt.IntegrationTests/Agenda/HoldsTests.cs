using System.Net;
using System.Net.Http.Json;
using Flt.Application.Agenda;
using Flt.Domain.Agenda;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Agenda;

/// <summary>CIT-04, CIT-05 (en una sola petición), CIT-06 y BOT-07: apartar, liberar y confirmar horas.</summary>
public class HoldsTests : AgendaTestBase
{
    private static async Task<Guid> HoldId(HttpResponseMessage response) => Guid.Parse((await Json(response)).GetProperty("id").GetString()!);

    private static async Task<AppointmentDto> Confirm(Api api, Guid holdId, Guid? orderId = null)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAgendaService>().ConfirmHoldAsync(holdId, orderId, default);
    }

    [Fact]
    public async Task CIT_04_a_hold_lasts_10_minutes_then_the_hour_comes_back_by_itself()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));

        var response = await Hold(api.Client, Tomorrow, "08:00");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var hold = await Json(response);
        Assert.Equal("08:00", hold.GetProperty("start").GetString());
        Assert.Equal("09:00", hold.GetProperty("end").GetString());
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime.AddMinutes(10), hold.GetProperty("expiresAt").GetDateTime().ToUniversalTime());
        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));

        api.Factory.Clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));

        api.Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task A_hold_leaves_room_for_the_travel_like_an_appointment()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));

        await Hold(api.Client, Tomorrow, "09:00");

        var slots = await SlotsOn(api.Client, Tomorrow);
        Assert.DoesNotContain("10:00", slots);
        Assert.Contains("11:00", slots);
    }

    [Fact]
    public async Task A_second_client_asking_for_a_held_hour_gets_409_with_other_hours()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        await Hold(api.Client, Tomorrow, "08:00");

        var response = await Hold(api.Client, Tomorrow, "08:00");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await Json(response);
        Assert.Equal("HORA_NO_DISPONIBLE", error.GetProperty("code").GetString());
        var alternatives = error.GetProperty("data").GetProperty("days").EnumerateArray()
            .Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd")).GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();
        Assert.Equal(["10:00"], alternatives); // tras 8:00–9:00 hacen falta 50 minutos de viaje y margen
        Assert.Equal(1, await Read(api, db => db.SlotHolds.CountAsync()));
    }

    [Theory]
    [InlineData("07:00")] // fuera de las horas publicadas
    [InlineData("08:15")] // fuera de la cuadrícula de 30 minutos
    public async Task An_hour_that_is_not_offered_cannot_be_held(string start)
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));

        var response = await Hold(api.Client, Tomorrow, start);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(response));
        Assert.Equal(0, await Read(api, db => db.SlotHolds.CountAsync()));
    }

    [Theory]
    [InlineData("mañana", "08:00")]
    [InlineData("2026-03-11", "las ocho")]
    [InlineData("2026-03-11", "25:00")]
    public async Task A_date_or_time_that_is_not_one_is_a_bad_request(string date, string start)
    {
        using var api = await Create();

        var response = await api.Client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date, start });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("HORA_INVALIDA", await Code(response));
    }

    [Fact]
    public async Task A_day_after_the_14_days_cannot_be_held()
    {
        using var api = await Create();

        var response = await Hold(api.Client, Today.AddDays(14), "08:00");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task An_out_of_zone_point_cannot_hold_an_hour()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        api.Travel.Meters = 20000;

        Assert.Equal(HttpStatusCode.Conflict, (await Hold(api.Client, Tomorrow, "08:00")).StatusCode);
    }

    [Fact]
    public async Task Choosing_another_hour_replaces_the_previous_hold_of_the_same_client()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));
        var first = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));

        var second = await Hold(api.Client, Tomorrow, "10:00", replace: first);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await Read(api, db => db.SlotHolds.CountAsync()));
        Assert.Contains("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task A_client_can_replace_a_hold_with_the_same_hour()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));
        var first = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));

        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "08:00", replace: first)).StatusCode);
    }

    [Fact]
    public async Task Releasing_a_hold_gives_the_hour_back_and_releasing_an_unknown_one_is_harmless()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));
        var id = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));

        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"/v1/visits/holds/{id}")).StatusCode);
        Assert.Contains("08:00", await SlotsOn(api.Client, Tomorrow));
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"/v1/visits/holds/{Guid.NewGuid()}")).StatusCode);
    }

    // --- CIT-06 -------------------------------------------------------------------------------------------

    [Fact]
    public async Task CIT_06_confirming_a_hold_creates_a_pending_appointment_that_keeps_the_hour()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        var holdId = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        var orderId = Guid.NewGuid();

        var appointment = await Confirm(api, holdId, orderId);

        Assert.Equal("Pending", appointment.Status);
        Assert.Equal("08:00", appointment.Start);
        var stored = await Read(api, db => db.Appointments.SingleAsync());
        Assert.Equal(AppointmentStatus.Pending, stored.Status);
        Assert.Equal(orderId, stored.OrderId);
        Assert.Equal(Utc(Tomorrow, "08:00"), stored.StartUtc);
        Assert.Equal(Utc(Tomorrow, "09:00"), stored.EndUtc);
        Assert.Equal(0, await Read(api, db => db.SlotHolds.CountAsync()));
        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));

        // El apartado venció, pero la cita sigue ocupando la hora.
        api.Factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task CIT_06_the_appointment_keeps_the_estimated_travel_from_the_previous_visit()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await Confirm(api, await HoldId(await Hold(api.Client, Tomorrow, "08:00")));
        await Confirm(api, await HoldId(await Hold(api.Client, Tomorrow, "10:00")));

        var stored = (await Read(api, db => db.Appointments.OrderBy(a => a.StartUtc).ToListAsync()));

        Assert.Null(stored[0].TravelMinutesBefore);
        Assert.Equal(35, stored[1].TravelMinutesBefore);
    }

    [Fact]
    public async Task CIT_06_a_rejected_appointment_gives_the_hour_back()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));
        var appointment = await Confirm(api, await HoldId(await Hold(api.Client, Tomorrow, "08:00")));

        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            (await db.Appointments.FindAsync(appointment.Id))!.Reject();
            await db.SaveChangesAsync();
        }

        Assert.Contains("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task Confirming_an_unknown_hold_is_a_404_and_a_hold_cannot_be_confirmed_twice()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));
        var holdId = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        await Confirm(api, holdId);

        var again = await Assert.ThrowsAsync<Flt.Application.Common.ApiException>(() => Confirm(api, holdId));
        var unknown = await Assert.ThrowsAsync<Flt.Application.Common.ApiException>(() => Confirm(api, Guid.NewGuid()));

        Assert.Equal("APARTADO_NO_ENCONTRADO", again.Code);
        Assert.Equal("APARTADO_NO_ENCONTRADO", unknown.Code);
        Assert.Equal(1, await Read(api, db => db.Appointments.CountAsync()));
    }

    // --- BOT-07 -------------------------------------------------------------------------------------------

    [Fact]
    public async Task BOT_07_if_the_hour_was_taken_while_the_hold_expired_confirming_fails_with_other_hours()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        var first = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "08:00")).StatusCode); // otra persona se queda con la hora

        var error = await Assert.ThrowsAsync<Flt.Application.Common.ApiException>(() => Confirm(api, first));

        Assert.Equal("HORA_NO_DISPONIBLE", error.Code);
        Assert.NotNull(error.Details);
        Assert.Equal(0, await Read(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task If_the_hold_expired_but_nobody_took_the_hour_confirming_still_works()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        var holdId = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(11));

        var appointment = await Confirm(api, holdId);

        Assert.Equal("08:00", appointment.Start);
        Assert.Equal(1, await Read(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task If_the_availability_was_reduced_meanwhile_confirming_a_lapsed_hold_fails()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "11:00"));
        var holdId = await HoldId(await Hold(api.Client, Tomorrow, "10:00"));
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(11));
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));

        var error = await Assert.ThrowsAsync<Flt.Application.Common.ApiException>(() => Confirm(api, holdId));

        Assert.Equal("HORA_NO_DISPONIBLE", error.Code);
    }
}
