using System.Net;
using Flt.Domain.Pickup;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Pickup;

/// <summary>TIE-01: el cliente solo ve puntos activos con horas publicadas y cupo libre.</summary>
public class PickupHoursTests : PickupTestBase
{
    [Fact]
    public async Task TIE_01_with_no_points_the_list_is_empty()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/pickup-points");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await Json(response)).EnumerateArray());
    }

    [Fact]
    public async Task TIE_01_a_point_that_reaches_its_capacity_in_an_hour_stops_offering_that_hour_and_keeps_the_others()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client, capacity: 2);
        await Publish(client, point, 2, Block("09:00", "12:00"));
        Assert.Equal(["09:00", "10:00", "11:00"], await SlotsOf(client, point, 2));

        await AddBookings(factory, point, 2, 10, 1);
        Assert.Equal(["09:00", "10:00", "11:00"], await SlotsOf(client, point, 2)); // queda un lugar

        await AddBookings(factory, point, 2, 10, 1);
        Assert.Equal(["09:00", "11:00"], await SlotsOf(client, point, 2)); // llegó al cupo
    }

    [Fact]
    public async Task TIE_01_released_and_expired_bookings_do_not_count_but_confirmed_and_live_holds_do()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client, capacity: 1);
        await Publish(client, point, 1, Block("09:00", "13:00"));
        var now = factory.Clock.UtcNow.UtcDateTime;

        await AddBookings(factory, point, 1, 9, 1, make: start => PickupBooking.Confirmed(point, start, null, now));
        await AddBookings(factory, point, 1, 10, 1, make: start => { var b = PickupBooking.Confirmed(point, start, null, now); b.Release(); return b; });
        await AddBookings(factory, point, 1, 11, 1, make: start => PickupBooking.Hold(point, start, now.AddMinutes(-1), now)); // vencido
        await AddBookings(factory, point, 1, 12, 1, make: start => PickupBooking.Hold(point, start, now.AddMinutes(10), now)); // vigente

        Assert.Equal(["10:00", "11:00"], await SlotsOf(client, point, 1));

        factory.Clock.Advance(TimeSpan.FromMinutes(11)); // el apartado de las 12:00 vence
        Assert.Equal(["10:00", "11:00", "12:00"], await SlotsOf(client, point, 1));
    }

    [Fact]
    public async Task TIE_01_the_list_only_has_active_points_with_published_hours_and_room()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var withHours = await CreatePoint(client, "Con horas");
        var withoutHours = await CreatePoint(client, "Sin horas");
        var inactive = await CreatePoint(client, "Inactivo");
        var full = await CreatePoint(client, "Lleno", capacity: 1);
        var partlyFull = await CreatePoint(client, "Con una hora libre", capacity: 1);
        await Publish(client, withHours, 1, Block("09:00", "10:00"));
        await Publish(client, inactive, 1, Block("09:00", "10:00"));
        await Publish(client, full, 1, Block("09:00", "10:00"));
        await Publish(client, partlyFull, 1, Block("09:00", "11:00"));
        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{inactive}", new { name = "Inactivo", address = "Calle Ficticia 1", hourlyCapacity = 2, isActive = false, latitude = Latitude, longitude = Longitude });
        await AddBookings(factory, point: full, dayOffset: 1, hour: 9, count: 1);
        await AddBookings(factory, point: partlyFull, dayOffset: 1, hour: 9, count: 1);

        var ids = await PublicPointIds(client);

        Assert.Equal(new[] { withHours, partlyFull }.Order(), ids.Order());
        Assert.DoesNotContain(withoutHours, ids);
    }

    [Fact]
    public async Task TIE_01_the_public_list_shows_the_name_and_address_but_never_the_capacity_or_the_state()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client, "Punto Ficticio");
        await Publish(client, point, 1, Block("09:00", "10:00"));

        var entry = (await Json(await client.GetAsync("/v1/pickup-points")))[0];

        Assert.Equal(["address", "id", "latitude", "longitude", "name"], entry.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("Punto Ficticio", entry.GetProperty("name").GetString());
        Assert.Equal("Calle Ficticia 123, Santo Domingo Este", entry.GetProperty("address").GetString());
    }

    [Fact]
    public async Task TIE_01_an_inactive_or_unknown_point_has_no_hours_and_answers_404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var inactive = await CreatePoint(client, active: false);

        foreach (var id in new[] { inactive, Guid.NewGuid() })
        {
            var response = await client.GetAsync($"/v1/pickup-points/{id}/hours");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(response));
        }
    }

    [Fact]
    public async Task TIE_01_reactivating_a_point_offers_its_hours_again()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await Publish(client, point, 1, Block("09:00", "10:00"));
        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{point}", new { name = "Punto de prueba", address = "Calle Ficticia 1", hourlyCapacity = 2, isActive = false, latitude = Latitude, longitude = Longitude });
        Assert.Empty(await PublicPointIds(client));

        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{point}", new { name = "Punto de prueba", address = "Calle Ficticia 1", hourlyCapacity = 2, isActive = true, latitude = Latitude, longitude = Longitude });

        Assert.Equal(["09:00"], await SlotsOf(client, point, 1));
    }

    [Fact]
    public async Task TIE_01_only_the_next_14_days_are_offered()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await Publish(client, point, 13, Block("09:00", "10:00"));

        var hours = await Json(await client.GetAsync($"/v1/pickup-points/{point}/hours"));

        var days = hours.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(14, days.Count);
        Assert.Equal(D(0), days[0].GetProperty("date").GetString());
        Assert.Equal(D(13), days[^1].GetProperty("date").GetString());
        Assert.Equal(["09:00"], await SlotsOf(client, point, 13));
        Assert.Equal(point, hours.GetProperty("pointId").GetGuid());

        var past = await Publish(client, point, 14, Block("09:00", "10:00"));
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(past));
    }

    [Fact]
    public async Task TIE_01_an_hour_that_has_already_started_today_is_not_offered()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await Publish(client, point, 0, Block("08:00", "14:00")); // ahora son las 11:00 en Santo Domingo

        Assert.Equal(["12:00", "13:00"], await SlotsOf(client, point, 0));
    }

    [Fact]
    public async Task TIE_01_hours_are_whole_hours_inside_each_block()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await Publish(client, point, 1, Block("08:30", "10:30"), Block("14:00", "14:45"));

        Assert.Equal(["09:00"], await SlotsOf(client, point, 1));
    }

    [Fact]
    public async Task TIE_01_a_booking_of_another_point_does_not_take_a_place()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var a = await CreatePoint(client, "A", capacity: 1);
        var b = await CreatePoint(client, "B", capacity: 1);
        await Publish(client, a, 1, Block("09:00", "10:00"));
        await Publish(client, b, 1, Block("09:00", "10:00"));

        await AddBookings(factory, a, 1, 9, 1);

        Assert.Empty(await SlotsOf(client, a, 1));
        Assert.Equal(["09:00"], await SlotsOf(client, b, 1));
    }

    [Fact]
    public async Task The_public_routes_need_no_session()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/pickup-points")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/v1/pickup-points/{point}/hours")).StatusCode);
    }
}
