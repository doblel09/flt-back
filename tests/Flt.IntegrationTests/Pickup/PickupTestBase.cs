using System.Net.Http.Json;
using System.Text.Json;
using Flt.Domain.Agenda;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Settings;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Pickup;

/// <summary>Lo común de las pruebas de puntos de recogida. Hoy en las pruebas es martes 10 de marzo de 2026, 11:00 en Santo Domingo.</summary>
public abstract class PickupTestBase : SettingsTestBase
{
    protected const string Intercom = "/v1/panel/availability/intercom";
    protected static readonly DateOnly Today = new(2026, 3, 10);
    protected static readonly Guid SalespersonId = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    /// <summary>Una ubicación ficticia en Santo Domingo Este (TIE-08).</summary>
    protected const double Latitude = 18.4861;
    protected const double Longitude = -69.8312;

    protected static string D(int offset) => Today.AddDays(offset).ToString("yyyy-MM-dd");

    protected static object Block(string start, string end) => new { start, end };

    protected static Task<HttpResponseMessage> AsSalesperson(HttpClient client, HttpMethod method, string url, object? body = null)
        => client.SendAsync(Request(method, url, "Salesperson", SalespersonId, body));

    protected static async Task<Guid> CreatePoint(HttpClient client, string name = "Punto de prueba", int capacity = 2, bool active = true)
    {
        var created = await Json(await AsAdmin(client, HttpMethod.Post, "/v1/panel/pickup-points", new { name, address = "Calle Ficticia 123, Santo Domingo Este", hourlyCapacity = capacity, latitude = Latitude, longitude = Longitude }));
        var id = created.GetProperty("id").GetGuid();
        if (!active) await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", new { name, address = "Calle Ficticia 123, Santo Domingo Este", hourlyCapacity = capacity, isActive = false, latitude = Latitude, longitude = Longitude });
        return id;
    }

    protected static Task<HttpResponseMessage> Publish(HttpClient client, Guid point, int dayOffset, params object[] blocks)
        => AsSalesperson(client, HttpMethod.Put, $"/v1/panel/pickup-points/{point}/availability", new { date = D(dayOffset), blocks });

    protected static async Task<string[]> BlocksOf(HttpClient client, Guid point, int dayOffset)
    {
        var calendar = await Json(await AsSalesperson(client, HttpMethod.Get, $"/v1/panel/pickup-points/{point}/availability"));
        return DayBlocks(calendar, dayOffset);
    }

    protected static async Task<string[]> IntercomBlocksOf(HttpClient client, int dayOffset)
        => DayBlocks(await Json(await AsTechnician(client, HttpMethod.Get, Intercom)), dayOffset);

    private static string[] DayBlocks(JsonElement calendar, int dayOffset)
    {
        var day = calendar.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == D(dayOffset));
        return day.GetProperty("blocks").EnumerateArray().Select(b => $"{b.GetProperty("start").GetString()}-{b.GetProperty("end").GetString()}").ToArray();
    }

    /// <summary>Las horas que el cliente ve de un punto un día: «10:00», «11:00»…</summary>
    protected static async Task<string[]> SlotsOf(HttpClient client, Guid point, int dayOffset)
    {
        var hours = await Json(await client.GetAsync($"/v1/pickup-points/{point}/hours"));
        var day = hours.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == D(dayOffset));
        return day.GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();
    }

    protected static async Task<Guid[]> PublicPointIds(HttpClient client)
        => (await Json(await client.GetAsync("/v1/pickup-points"))).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToArray();

    /// <summary>La hora de Santo Domingo (día y hora entera) convertida a UTC, como se guarda.</summary>
    protected static DateTime Utc(int dayOffset, int hour) => LocalTime.ToUtc(Today.AddDays(dayOffset), hour * 60);

    protected static async Task AddBookings(ApiFactory factory, Guid point, int dayOffset, int hour, int count, Action<PickupBooking>? change = null,
        Func<DateTime, PickupBooking>? make = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        for (var i = 0; i < count; i++)
        {
            var booking = make is null ? PickupBooking.Confirmed(point, Utc(dayOffset, hour), null, factory.Clock.UtcNow.UtcDateTime) : make(Utc(dayOffset, hour));
            change?.Invoke(booking);
            db.PickupBookings.Add(booking);
        }

        await db.SaveChangesAsync();
    }
}
