using System.Net;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Settings;

/// <summary>TAR-01, TAR-02 y TAR-07: el punto de partida y las tarifas.</summary>
public class RatesTests : SettingsTestBase
{
    [Fact]
    public async Task TAR_01_without_a_saved_start_point_there_is_no_point_and_no_visits_are_offered()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Get, "/v1/panel/rates");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rates = await Json(response);
        Assert.False(rates.GetProperty("hasStartPoint").GetBoolean());
        Assert.Equal(JsonValueKindNull, rates.GetProperty("startLatitude").ValueKind);
        Assert.Equal(JsonValueKindNull, rates.GetProperty("startLongitude").ValueKind);
        // Valores iniciales: tarifas en cero hasta que el negocio las defina, 15 km y 15 minutos.
        Assert.Equal(0m, rates.GetProperty("baseFee").GetDecimal());
        Assert.Equal(0m, rates.GetProperty("perKmFee").GetDecimal());
        Assert.Equal(15, rates.GetProperty("coverageKm").GetInt32());
        Assert.Equal(15, rates.GetProperty("bufferMinutes").GetInt32());
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Fact]
    public async Task TAR_01_saving_the_start_point_keeps_it_and_turns_visits_on()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var saved = await AsTechnician(client, HttpMethod.Put, "/v1/panel/rates", ValidRates());
        var read = await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/rates"));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(read.GetProperty("hasStartPoint").GetBoolean());
        Assert.Equal(18.4861, read.GetProperty("startLatitude").GetDouble());
        Assert.Equal(-69.9312, read.GetProperty("startLongitude").GetDouble());
        Assert.Equal(1000m, read.GetProperty("baseFee").GetDecimal());
        Assert.Equal(50m, read.GetProperty("perKmFee").GetDecimal());
    }

    [Fact]
    public async Task TAR_01_saving_with_no_coordinates_removes_the_point()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsTechnician(client, HttpMethod.Put, "/v1/panel/rates", ValidRates());

        await AsTechnician(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(lat: null, lng: null));

        Assert.False((await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/rates"))).GetProperty("hasStartPoint").GetBoolean());
    }

    [Theory]
    [InlineData(18.4861, null, "startLongitude")]
    [InlineData(null, -69.9, "startLatitude")]
    [InlineData(95.0, -69.9, "startLatitude")]
    [InlineData(18.4, 190.0, "startLongitude")]
    public async Task TAR_01_half_a_point_or_one_out_of_range_is_rejected_naming_the_field(double? lat, double? lng, string field)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(lat: lat, lng: lng));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("TARIFA_INVALIDA", await Code(response));
        Assert.Equal([field], await Fields(response));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1500.75, 62.5)]
    public async Task TAR_02_fees_of_zero_or_more_are_saved(double baseFee, double perKm)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates((decimal)baseFee, (decimal)perKm));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rates = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/rates"));
        Assert.Equal((decimal)baseFee, rates.GetProperty("baseFee").GetDecimal());
        Assert.Equal((decimal)perKm, rates.GetProperty("perKmFee").GetDecimal());
    }

    [Fact]
    public async Task TAR_02_a_negative_rate_is_rejected_and_nothing_changes()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(1000m, 50m));
        var historyBefore = await Read(factory, db => db.AuditEntries.CountAsync());

        var response = await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(-1m, -5m, coverage: 0, buffer: -1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("TARIFA_INVALIDA", await Code(response));
        Assert.Equal(["baseFee", "perKmFee", "coverageKm", "bufferMinutes"], await Fields(response));
        var rates = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/rates"));
        Assert.Equal(1000m, rates.GetProperty("baseFee").GetDecimal());
        Assert.Equal(historyBefore, await Read(factory, db => db.AuditEntries.CountAsync())); // lo rechazado no deja historial
    }

    [Fact]
    public async Task TAR_02_a_missing_number_is_a_bad_request_and_not_a_zero()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", new { perKmFee = 50, coverageKm = 15, bufferMinutes = 15 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
        Assert.Contains("BaseFee", await Fields(response));
    }

    [Fact]
    public async Task TAR_02_changing_the_rate_per_kilometer_records_who_old_value_new_value_and_when()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(perKm: 50m));
        factory.Clock.Advance(TimeSpan.FromHours(2));

        await AsTechnician(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(perKm: 65.5m));

        var entries = await Read(factory, db => db.AuditEntries.Where(e => e.Action == "Updated.PerKmFee").OrderBy(e => e.CreatedAt).ToListAsync());
        Assert.Equal(2, entries.Count);
        var change = entries[1];
        Assert.Equal("ServiceRates", change.EntityType);
        Assert.Equal("50.00", change.OldValue);
        Assert.Equal("65.50", change.NewValue);
        Assert.Equal(TechnicianId, change.UserId);
        Assert.Equal(factory.Clock.UtcNow, change.CreatedAt);
        Assert.Equal(AdminId, entries[0].UserId);
    }

    [Fact]
    public async Task TAR_02_only_what_changed_is_recorded_and_saving_the_same_values_records_nothing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates());
        var before = await Read(factory, db => db.AuditEntries.CountAsync());

        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates());
        Assert.Equal(before, await Read(factory, db => db.AuditEntries.CountAsync()));

        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(baseFee: 1200m));
        var added = (await Read(factory, db => db.AuditEntries.ToListAsync())).Skip(before).ToList();
        Assert.Equal(["Updated.BaseFee"], added.Select(e => e.Action));
    }

    [Fact]
    public async Task TAR_02_moving_the_start_point_is_recorded_too()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates());

        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(lat: 18.5, lng: -69.8));

        var move = Assert.Single(await Read(factory, db => db.AuditEntries.Where(e => e.Action == "Updated.StartPoint" && e.OldValue != null).ToListAsync()));
        Assert.Equal("18.486100,-69.931200", move.OldValue);
        Assert.Equal("18.500000,-69.800000", move.NewValue);
    }

    [Fact]
    public async Task TAR_07_the_rates_and_the_start_point_are_not_for_visitors_or_the_salesperson()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/v1/panel/rates"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", body: ValidRates()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Get, "/v1/panel/rates", "Salesperson", Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Salesperson", Guid.NewGuid(), ValidRates()))).StatusCode);
    }

    [Fact]
    public async Task TAR_07_no_public_answer_carries_the_coordinates_or_the_business_address()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(lat: 18.486123, lng: -69.931234));
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/business", new { name = "FLT Technologies", invoiceAddress = "Calle Secreta 99, Santo Domingo Este" });

        foreach (var url in new[] { "/v1/brands", "/v1/health" })
        {
            var text = await (await client.GetAsync(url)).Content.ReadAsStringAsync();

            Assert.DoesNotContain("18.486", text);
            Assert.DoesNotContain("69.931", text);
            Assert.DoesNotContain("atitude", text);
            Assert.DoesNotContain("ongitude", text);
            Assert.DoesNotContain("Calle Secreta", text);
        }
    }
}
