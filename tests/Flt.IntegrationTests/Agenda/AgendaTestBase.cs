using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Agenda;

/// <summary>
/// Lo común de las pruebas de horas y apartados. Hoy en las pruebas es martes 10 de marzo de 2026, 11:00 en Santo Domingo.
/// Mañana (miércoles 11) es el día de casi todas las pruebas.
/// </summary>
public abstract class AgendaTestBase
{
    protected static readonly DateOnly Today = new(2026, 3, 10);
    protected static readonly DateOnly Tomorrow = Today.AddDays(1);
    protected static readonly object Door = new { latitude = 18.4861, longitude = -69.8312 };
    protected static readonly Guid AdminId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    protected sealed class Api(ApiFactory factory, FakeTravelTimeProvider travel) : IDisposable
    {
        public ApiFactory Factory { get; } = factory;
        public FakeTravelTimeProvider Travel { get; } = travel;
        public HttpClient Client { get; } = factory.CreateClient();

        public void Dispose() => Factory.Dispose();
    }

    /// <summary>Una API con el servicio de rutas falso (35 minutos de viaje, 8.4 km), tarifas y punto de partida listos.</summary>
    protected static async Task<Api> Create(bool startPoint = true, Action<Dictionary<string, string?>>? configure = null)
    {
        var travel = new FakeTravelTimeProvider { Seconds = 35 * 60 };
        var api = new Api(new ApiFactory(configure: configure, configureServices: s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(travel);
        }), travel);
        await SetRates(api.Client, startPoint);
        return api;
    }

    protected static HttpRequestMessage Request(HttpMethod method, string url, string? role, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null) request.Headers.Add(TestAuthHandler.RoleHeader, role);
        if (role is not null) request.Headers.Add(TestAuthHandler.UserHeader, AdminId.ToString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    protected static async Task SetRates(HttpClient client, bool startPoint = true)
    {
        var body = new { baseFee = 1000, perKmFee = 50, coverageKm = 15, bufferMinutes = 15, startLatitude = startPoint ? (double?)18.5 : null, startLongitude = startPoint ? (double?)-69.85 : null };
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Administrator", body))).StatusCode);
    }

    protected static async Task Publish(HttpClient client, DateOnly day, params (string Start, string End)[] blocks)
    {
        var body = new { date = day.ToString("yyyy-MM-dd"), blocks = blocks.Select(b => new { start = b.Start, end = b.End }).ToArray() };
        var response = await client.SendAsync(Request(HttpMethod.Put, "/v1/panel/availability/intercom", "Technician", body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    protected static async Task<string> Code(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString()!;

    protected static Task<HttpResponseMessage> PostSlots(HttpClient client, object? point = null) => client.PostAsJsonAsync("/v1/visits/slots", point ?? Door);

    /// <summary>Las horas de un día, como «08:00»; vacío si no se ofrece ninguna.</summary>
    protected static async Task<string[]> SlotsOn(HttpClient client, DateOnly day, object? point = null)
    {
        var slots = await Json(await PostSlots(client, point));
        return DaySlots(slots, day);
    }

    protected static string[] DaySlots(JsonElement slots, DateOnly day)
        => slots.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd"))
            .GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();

    protected static Task<HttpResponseMessage> Hold(HttpClient client, DateOnly day, string start, object? point = null, Guid? replace = null)
    {
        var (lat, lon) = point is null ? (18.4861, -69.8312) : ((double)point.GetType().GetProperty("latitude")!.GetValue(point)!, (double)point.GetType().GetProperty("longitude")!.GetValue(point)!);
        return client.PostAsJsonAsync("/v1/visits/holds", new { latitude = lat, longitude = lon, date = day.ToString("yyyy-MM-dd"), start, replaceHoldId = replace });
    }

    /// <summary>La hora local de Santo Domingo como UTC (UTC-4, sin horario de verano).</summary>
    protected static DateTime Utc(DateOnly day, string time) => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.Parse(time)).AddHours(4), DateTimeKind.Utc);

    protected static async Task<Appointment> AddAppointment(Api api, DateOnly day, string start, string end, AppointmentStatus status = AppointmentStatus.Pending)
    {
        using var scope = api.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        var appointment = Appointment.Create(Area.Intercom, Utc(day, start), Utc(day, end), 18.47, -69.9, null, api.Factory.Clock.UtcNow.UtcDateTime);
        if (status == AppointmentStatus.Approved) appointment.Approve();
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment;
    }

    protected static async Task<T> Read<T>(Api api, Func<FltDbContext, Task<T>> query)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }
}
