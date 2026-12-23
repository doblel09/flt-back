using System.Net;
using Flt.Domain.Agenda;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Agenda;

/// <summary>CIT-01, CIT-02, CIT-03 y TAR-01: las horas que se ofrecen.</summary>
public class SlotsTests : AgendaTestBase
{
    [Fact]
    public async Task CIT_01_the_answer_covers_14_days_from_today_and_offers_only_the_published_hours_every_30_minutes()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"), ("13:00", "14:30"));

        var response = await PostSlots(api.Client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var slots = await Json(response);
        Assert.Equal("Covered", slots.GetProperty("status").GetString());
        var days = slots.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(14, days.Count);
        Assert.Equal(Today.ToString("yyyy-MM-dd"), days[0].GetProperty("date").GetString());
        Assert.Equal(Today.AddDays(13).ToString("yyyy-MM-dd"), days[13].GetProperty("date").GetString());
        Assert.Equal(["08:00", "08:30", "09:00", "13:00", "13:30"], DaySlots(slots, Tomorrow));
        Assert.All(days.Where(d => d.GetProperty("date").GetString() != Tomorrow.ToString("yyyy-MM-dd")), d => Assert.Empty(d.GetProperty("slots").EnumerateArray()));
    }

    [Fact]
    public async Task CIT_01_each_slot_carries_its_end_one_hour_later()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "09:00"));

        var day = (await Json(await PostSlots(api.Client))).GetProperty("days").EnumerateArray().Single(d => d.GetProperty("slots").GetArrayLength() > 0);

        Assert.Equal("08:00", day.GetProperty("slots")[0].GetProperty("start").GetString());
        Assert.Equal("09:00", day.GetProperty("slots")[0].GetProperty("end").GetString());
    }

    [Fact]
    public async Task CIT_01_a_day_with_no_published_hours_offers_nothing()
    {
        using var api = await Create();

        Assert.Empty(await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task CIT_01_today_only_offers_hours_after_now()
    {
        using var api = await Create();
        await Publish(api.Client, Today, ("08:00", "14:00")); // ahora son las 11:00 en Santo Domingo

        var slots = await SlotsOn(api.Client, Today);

        Assert.Equal(["11:30", "12:00", "12:30", "13:00"], slots);
    }

    [Fact]
    public async Task CIT_01_publishing_the_last_day_of_the_window_offers_it()
    {
        using var api = await Create();
        await Publish(api.Client, Today.AddDays(13), ("08:00", "09:00"));

        Assert.Equal(["08:00"], await SlotsOn(api.Client, Today.AddDays(13)));
    }

    [Fact]
    public async Task CIT_02_after_an_appointment_from_9_to_10_with_35_minutes_of_travel_the_first_hour_is_11()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "09:00", "10:00");

        var slots = await SlotsOn(api.Client, Tomorrow);

        // 8:00 termina a las 9:00, justo cuando empieza la cita: no queda viaje. Después: 10:00 + 35 + 15 = 10:50 → 11:00.
        Assert.Equal("11:00", slots[0]);
        Assert.DoesNotContain("10:00", slots);
        Assert.DoesNotContain("10:30", slots);
    }

    [Fact]
    public async Task CIT_02_the_hours_around_an_appointment_leave_the_travel_and_the_margin_on_both_sides()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "12:00", "13:00");

        var slots = await SlotsOn(api.Client, Tomorrow);

        Assert.Contains("10:00", slots);       // termina 11:00 + 50 min = 11:50 ≤ 12:00
        Assert.DoesNotContain("10:30", slots);
        Assert.DoesNotContain("12:00", slots);
        Assert.DoesNotContain("13:30", slots); // 13:00 + 50 = 13:50 > 13:30
        Assert.Contains("14:00", slots);
    }

    [Fact]
    public async Task CIT_02_a_visit_at_2_pm_leaves_12_as_the_last_hour_before_it()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "14:00", "15:00");

        var slots = await SlotsOn(api.Client, Tomorrow);

        Assert.Contains("12:00", slots);
        Assert.DoesNotContain("12:30", slots);
        Assert.DoesNotContain("13:00", slots);
    }

    [Fact]
    public async Task CIT_02_the_margin_comes_from_settings()
    {
        using var api = await Create();
        api.Travel.Seconds = 25 * 60;
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "12:00", "13:00");
        Assert.DoesNotContain("10:30", await SlotsOn(api.Client, Tomorrow)); // 11:30 + 25 + 15 = 12:10 > 12:00

        await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Administrator",
            new { baseFee = 1000, perKmFee = 50, coverageKm = 15, bufferMinutes = 0, startLatitude = 18.5, startLongitude = -69.85 }));

        Assert.Contains("10:30", await SlotsOn(api.Client, Tomorrow)); // 11:30 + 25 = 11:55 ≤ 12:00
    }

    [Fact]
    public async Task CIT_02_the_travel_is_measured_between_the_visits_not_a_fixed_number()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "09:00", "10:00");
        api.Travel.Seconds = 5 * 60;

        var slots = await SlotsOn(api.Client, Tomorrow);

        Assert.Contains("10:30", slots); // 10:00 + 5 + 15 = 10:20
    }

    [Fact]
    public async Task CIT_02_a_rejected_or_cancelled_appointment_does_not_take_the_hour()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));
        var appointment = await AddAppointment(api, Tomorrow, "08:00", "09:00");
        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));

        using (var scope = api.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            var stored = await db.Appointments.FindAsync(appointment.Id);
            stored!.Reject();
            await db.SaveChangesAsync();
        }

        Assert.Contains("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    [Fact]
    public async Task CIT_03_the_first_visit_of_the_day_can_start_at_opening_even_with_35_minutes_from_the_start_point()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));

        Assert.Equal("08:00", (await SlotsOn(api.Client, Tomorrow))[0]);
    }

    [Fact]
    public async Task An_approved_appointment_takes_its_hour_too()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "10:00"));
        await AddAppointment(api, Tomorrow, "08:00", "09:00", AppointmentStatus.Approved);

        Assert.DoesNotContain("08:00", await SlotsOn(api.Client, Tomorrow));
    }

    // --- TAR-01 y cobertura ------------------------------------------------------------------------------

    [Fact]
    public async Task TAR_01_without_a_start_point_no_visit_is_offered()
    {
        using var api = await Create(startPoint: false);
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));

        var slots = await Json(await PostSlots(api.Client));

        Assert.Equal("Unavailable", slots.GetProperty("status").GetString());
        Assert.All(slots.GetProperty("days").EnumerateArray(), d => Assert.Empty(d.GetProperty("slots").EnumerateArray()));
    }

    [Fact]
    public async Task More_than_the_coverage_offers_no_hours()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));
        api.Travel.Meters = 15100;

        var slots = await Json(await PostSlots(api.Client));

        Assert.Equal("OutOfZone", slots.GetProperty("status").GetString());
        Assert.Empty(DaySlots(slots, Tomorrow));
    }

    [Fact]
    public async Task When_the_route_service_fails_no_hours_are_offered_and_the_answer_is_still_200()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));
        api.Travel.Fails = true;

        var response = await PostSlots(api.Client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Unavailable", (await Json(response)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_travel_between_visits_failing_also_offers_nothing_instead_of_guessing()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "17:00"));
        await AddAppointment(api, Tomorrow, "09:00", "10:00");
        api.Travel.FailsAfter = 1; // el cobro (punto de partida → puerta) responde; el viaje entre visitas no

        var slots = await Json(await PostSlots(api.Client));

        Assert.Equal("Unavailable", slots.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(95, 0)]
    [InlineData(0, 200)]
    public async Task A_point_outside_the_world_is_a_bad_request(double latitude, double longitude)
    {
        using var api = await Create();

        var response = await PostSlots(api.Client, new { latitude, longitude });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("UBICACION_INVALIDA", await Code(response));
    }

    [Fact]
    public async Task The_slots_are_public_and_never_carry_the_start_point()
    {
        using var api = await Create();
        await Publish(api.Client, Tomorrow, ("08:00", "12:00"));

        var text = await (await PostSlots(api.Client)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("18.5", text);
        Assert.DoesNotContain("-69.85", text);
    }
}
