using System.Net;
using Flt.Domain.Agenda;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Agenda;

/// <summary>La agenda del panel y DIS-05.</summary>
public class AgendaPanelTests : AgendaTestBase
{
    private const string Week = "/v1/panel/agenda/intercom?from=2026-03-09"; // lunes 9 al domingo 15

    private static async Task<JsonDay> Day(HttpClient client, DateOnly day, string role = "Technician")
    {
        var response = await client.SendAsync(Request(HttpMethod.Get, Week, role));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var found = (await Json(response)).GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd"));
        return new JsonDay(found);
    }

    private sealed record JsonDay(System.Text.Json.JsonElement Element)
    {
        public bool Closed => Element.GetProperty("closed").GetBoolean();
        public System.Text.Json.JsonElement[] Appointments => Element.GetProperty("appointments").EnumerateArray().ToArray();
        public string[] Blocks => Element.GetProperty("blocks").EnumerateArray().Select(b => $"{b.GetProperty("start").GetString()}-{b.GetProperty("end").GetString()}").ToArray();
    }

    [Fact]
    public async Task The_week_goes_from_monday_to_sunday_whatever_day_is_asked()
    {
        using var api = await Create();

        var response = await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/agenda/intercom?from=2026-03-12", "Technician")); // jueves
        var agenda = await Json(response);

        Assert.Equal("2026-03-09", agenda.GetProperty("from").GetString());
        Assert.Equal("2026-03-15", agenda.GetProperty("to").GetString());
        Assert.Equal(7, agenda.GetProperty("days").GetArrayLength());
    }

    [Fact]
    public async Task Without_a_date_it_is_the_current_week()
    {
        using var api = await Create();

        var agenda = await Json(await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/agenda/intercom", "Technician")));

        Assert.Equal("2026-03-09", agenda.GetProperty("from").GetString());
    }

    [Fact]
    public async Task A_day_without_hours_is_closed_and_one_with_hours_shows_them()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"), ("13:00", "17:00"));

        Assert.False((await Day(api.Client, Tomorrow)).Closed);
        Assert.Equal(["08:00-12:00", "13:00-17:00"], (await Day(api.Client, Tomorrow)).Blocks);
        Assert.True((await Day(api.Client, Today)).Closed);
    }

    [Fact]
    public async Task The_appointments_show_their_hour_status_and_the_travel_and_margin_before_the_second_one()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await Confirm(api, "09:00");
        await Confirm(api, "11:00");

        var day = await Day(api.Client, Tomorrow);

        Assert.Equal(2, day.Appointments.Length);
        Assert.Equal("09:00", day.Appointments[0].GetProperty("start").GetString());
        Assert.Equal("10:00", day.Appointments[0].GetProperty("end").GetString());
        Assert.Equal("Pending", day.Appointments[0].GetProperty("status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, day.Appointments[0].GetProperty("travelAndMarginMinutes").ValueKind);
        Assert.Equal(50, day.Appointments[1].GetProperty("travelAndMarginMinutes").GetInt32()); // 35 de viaje + 15 de margen
    }

    [Fact]
    public async Task Cancelled_and_rejected_appointments_are_not_in_the_agenda()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        var appointment = await AddAppointment(api, Tomorrow, "09:00", "10:00");
        using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(api.Factory.Services))
        {
            var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>(scope.ServiceProvider);
            (await db.Appointments.FindAsync(appointment.Id))!.Reject();
            await db.SaveChangesAsync();
        }

        Assert.Empty((await Day(api.Client, Tomorrow)).Appointments);
    }

    [Fact]
    public async Task An_appointment_at_the_end_of_the_local_day_stays_on_that_day()
    {
        using var api = await Create();
        await AddAppointment(api, Tomorrow, "22:00", "23:00"); // 02:00–03:00 UTC del día siguiente

        Assert.Single((await Day(api.Client, Tomorrow)).Appointments);
        Assert.Empty((await Day(api.Client, Tomorrow.AddDays(1))).Appointments);
    }

    [Fact]
    public async Task Each_agenda_is_for_its_own_roles_and_a_bad_date_is_a_bad_request()
    {
        using var api = await Create();

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.GetAsync(Week)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.SendAsync(Request(HttpMethod.Get, Week, "Salesperson"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Get, Week, "Administrator"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/agenda/electronics", "Technician"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/agenda/electronics", "Salesperson"))).StatusCode);
        var bad = await api.Client.SendAsync(Request(HttpMethod.Get, "/v1/panel/agenda/intercom?from=la-semana-que-viene", "Technician"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(bad));
    }

    // --- DIS-05 -------------------------------------------------------------------------------------------

    [Fact]
    public async Task DIS_05_reducing_a_day_keeps_the_approved_appointment_and_lists_it_in_the_notice()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        var kept = await AddAppointment(api, Tomorrow, "14:00", "15:00", AppointmentStatus.Approved);
        await AddAppointment(api, Tomorrow, "09:00", "10:00");

        var body = new { date = Tomorrow.ToString("yyyy-MM-dd"), blocks = new[] { new { start = "08:00", end = "12:00" } } };
        var response = await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/availability/intercom", "Technician", body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var notice = (await Json(response)).GetProperty("keptAppointments").EnumerateArray().ToList();
        var outside = Assert.Single(notice); // solo la de las 2:00 queda fuera de las nuevas horas
        Assert.Equal(kept.Id, outside.GetProperty("id").GetGuid());
        Assert.Equal("14:00", outside.GetProperty("start").GetString());
        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), outside.GetProperty("date").GetString());
        Assert.Equal(AppointmentStatus.Approved, (await Read(api, db => db.Appointments.FindAsync(kept.Id).AsTask()))!.Status);
        Assert.Equal(2, await Read(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task DIS_05_closing_a_day_lists_all_its_appointments_and_keeps_them()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "09:00", "10:00");

        var body = new { date = Tomorrow.ToString("yyyy-MM-dd"), blocks = Array.Empty<object>() };
        var response = await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/availability/intercom", "Technician", body));

        Assert.Single((await Json(response)).GetProperty("keptAppointments").EnumerateArray());
        Assert.Equal(1, await Read(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task DIS_05_a_range_also_lists_the_appointments_it_leaves_outside()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "14:00", "15:00");

        var body = new { from = Tomorrow.ToString("yyyy-MM-dd"), to = Tomorrow.ToString("yyyy-MM-dd"), weekdays = new[] { 0, 1, 2, 3, 4, 5, 6 }, blocks = new[] { new { start = "08:00", end = "12:00" } }, confirmReplace = true };
        var response = await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/availability/intercom/range", "Technician", body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single((await Json(response)).GetProperty("availability").GetProperty("keptAppointments").EnumerateArray());
    }

    [Fact]
    public async Task DIS_05_publishing_without_appointments_outside_the_hours_has_an_empty_notice()
    {
        using var api = await Create();

        var body = new { date = Tomorrow.ToString("yyyy-MM-dd"), blocks = new[] { new { start = "08:00", end = "12:00" } } };
        var response = await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/availability/intercom", "Technician", body));

        Assert.Empty((await Json(response)).GetProperty("keptAppointments").EnumerateArray());
    }

    private static async Task Confirm(Api api, string start)
    {
        var hold = await Json(await Hold(api.Client, Tomorrow, start));
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(api.Factory.Services);
        await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Flt.Application.Agenda.IAgendaService>(scope.ServiceProvider)
            .ConfirmHoldAsync(hold.GetProperty("id").GetGuid(), null, default);
    }
}
