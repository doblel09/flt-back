using System.Net;
using Flt.Application.Availability;
using Flt.Application.Common;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Pickup;

/// <summary>DIS-03: intercomunicación y electrónicos son independientes y, en electrónicos, cada punto tiene sus horas y su cupo.</summary>
public class PickupAvailabilityTests : PickupTestBase
{
    private static object Range(int from, int to, params object[] blocks)
        => new { from = D(from), to = D(to), weekdays = new[] { 0, 1, 2, 3, 4, 5, 6 }, blocks, confirmReplace = true };

    [Fact]
    public async Task DIS_03_changing_intercom_hours_never_changes_the_hours_of_the_points()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await Publish(client, point, 2, Block("10:00", "14:00"));
        await Publish(client, point, 3, Block("09:00", "10:00"));

        await AsTechnician(client, HttpMethod.Put, Intercom, new { date = D(2), blocks = new[] { Block("08:00", "12:00") } });
        await AsTechnician(client, HttpMethod.Put, $"{Intercom}/range", Range(1, 5, Block("07:00", "09:00")));
        await AsTechnician(client, HttpMethod.Put, Intercom, new { date = D(3), blocks = Array.Empty<object>() }); // cerrar

        Assert.Equal(["10:00-14:00"], await BlocksOf(client, point, 2));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, point, 3));
        Assert.Equal(["10:00", "11:00", "12:00", "13:00"], await SlotsOf(client, point, 2));
    }

    [Fact]
    public async Task DIS_03_changing_the_hours_of_a_point_never_changes_intercom()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        await AsTechnician(client, HttpMethod.Put, Intercom, new { date = D(2), blocks = new[] { Block("08:00", "12:00") } });
        await AsTechnician(client, HttpMethod.Put, Intercom, new { date = D(3), blocks = new[] { Block("08:00", "12:00") } });

        await Publish(client, point, 2, Block("15:00", "17:00"));
        await AsSalesperson(client, HttpMethod.Put, $"/v1/panel/pickup-points/{point}/availability/range", Range(1, 5, Block("13:00", "14:00")));
        await Publish(client, point, 3); // cierra el día del punto

        Assert.Equal(["08:00-12:00"], await IntercomBlocksOf(client, 2));
        Assert.Equal(["08:00-12:00"], await IntercomBlocksOf(client, 3));
        Assert.Equal(["13:00-14:00"], await BlocksOf(client, point, 2));
        Assert.Empty(await BlocksOf(client, point, 3));
    }

    [Fact]
    public async Task DIS_03_each_point_has_its_own_hours_closures_and_capacity()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var a = await CreatePoint(client, "A", capacity: 1);
        var b = await CreatePoint(client, "B", capacity: 3);
        await Publish(client, a, 2, Block("09:00", "11:00"));
        await Publish(client, b, 2, Block("14:00", "16:00"));
        await Publish(client, a, 4, Block("09:00", "10:00"));
        await Publish(client, b, 4, Block("09:00", "10:00"));

        await Publish(client, a, 4); // cerrar el día 4 solo en A
        await AddBookings(factory, a, 2, 9, 1); // A tiene cupo 1 y se llena
        await AddBookings(factory, b, 2, 14, 2); // B tiene cupo 3 y le queda un lugar

        Assert.Equal(["09:00-11:00"], await BlocksOf(client, a, 2));
        Assert.Equal(["14:00-16:00"], await BlocksOf(client, b, 2));
        Assert.Empty(await BlocksOf(client, a, 4));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, b, 4));
        Assert.Equal(["10:00"], await SlotsOf(client, a, 2));
        Assert.Equal(["14:00", "15:00"], await SlotsOf(client, b, 2));
    }

    [Fact]
    public async Task DIS_03_a_range_that_replaces_hours_asks_to_confirm_only_for_the_hours_of_that_point()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var a = await CreatePoint(client, "A");
        var b = await CreatePoint(client, "B");
        await Publish(client, b, 2, Block("09:00", "10:00")); // B tiene horas ese día; A no
        var body = new { from = D(1), to = D(3), weekdays = new[] { 0, 1, 2, 3, 4, 5, 6 }, blocks = new[] { Block("13:00", "15:00") } };

        var forA = await AsSalesperson(client, HttpMethod.Put, $"/v1/panel/pickup-points/{a}/availability/range", body);

        Assert.Equal(HttpStatusCode.OK, forA.StatusCode);
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, b, 2));
        var forB = await AsSalesperson(client, HttpMethod.Put, $"/v1/panel/pickup-points/{b}/availability/range", body);
        Assert.Equal("CONFIRMACION_REQUERIDA", await Code(forB));
    }

    [Fact]
    public async Task DIS_06_picked_dates_change_only_that_point_and_never_another_point_or_intercom()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var a = await CreatePoint(client, "A");
        var b = await CreatePoint(client, "B");
        await Publish(client, b, 3, Block("09:00", "10:00"));
        await AsTechnician(client, HttpMethod.Put, Intercom, new { date = D(3), blocks = new[] { Block("07:00", "08:00") } });
        var url = $"/v1/panel/pickup-points/{a}/availability/range";

        var response = await AsSalesperson(client, HttpMethod.Put, url, new { dates = new[] { D(1), D(3), D(5) }, blocks = new[] { Block("13:00", "15:00") } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        foreach (var offset in new[] { 1, 3, 5 }) Assert.Equal(["13:00-15:00"], await BlocksOf(client, a, offset));
        Assert.Empty(await BlocksOf(client, a, 2));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, b, 3));
        Assert.Empty(await BlocksOf(client, b, 1));
        Assert.Equal(["07:00-08:00"], await IntercomBlocksOf(client, 3));
        Assert.Empty(await IntercomBlocksOf(client, 1));
    }

    [Fact]
    public async Task DIS_06_picked_dates_that_replace_hours_of_the_point_ask_to_confirm_and_bad_dates_are_rejected()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var a = await CreatePoint(client, "A");
        var b = await CreatePoint(client, "B");
        await Publish(client, a, 2, Block("09:00", "10:00"));
        var urlA = $"/v1/panel/pickup-points/{a}/availability/range";
        var urlB = $"/v1/panel/pickup-points/{b}/availability/range";
        var blocks = new[] { Block("13:00", "15:00") };

        var ask = await AsSalesperson(client, HttpMethod.Put, urlA, new { dates = new[] { D(2), D(4) }, blocks });
        var other = await AsSalesperson(client, HttpMethod.Put, urlB, new { dates = new[] { D(2), D(4) }, blocks });
        var outside = await AsSalesperson(client, HttpMethod.Put, urlB, new { dates = new[] { D(1), D(14) }, blocks });
        var repeated = await AsSalesperson(client, HttpMethod.Put, urlB, new { dates = new[] { D(1), D(1) }, blocks });
        var empty = await AsSalesperson(client, HttpMethod.Put, urlB, new { dates = Array.Empty<string>(), blocks });

        Assert.Equal("CONFIRMACION_REQUERIDA", await Code(ask));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, a, 2));
        Assert.Empty(await BlocksOf(client, a, 4));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(outside));
        Assert.Equal("RANGO_INVALIDO", await Code(repeated));
        Assert.Equal("RANGO_INVALIDO", await Code(empty));
        Assert.Empty(await BlocksOf(client, b, 1));
    }

    [Fact]
    public async Task DIS_03_the_old_area_route_for_electronics_is_gone()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await AsSalesperson(client, HttpMethod.Get, "/v1/panel/availability/electronics")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsSalesperson(client, HttpMethod.Put, "/v1/panel/availability/electronics", new { date = D(1), blocks = new[] { Block("08:00", "12:00") } })).StatusCode);
    }

    [Fact]
    public async Task DIS_03_electronics_hours_without_a_point_or_intercom_hours_with_one_are_rejected_and_save_nothing()
    {
        using var factory = new ApiFactory();
        var point = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var availability = scope.ServiceProvider.GetRequiredService<IAvailabilityService>();
        var request = new SetDayRequest(D(1), [new TimeBlockDto("08:00", "12:00")]);

        var noPoint = await Assert.ThrowsAsync<ApiException>(() => availability.SetDayAsync(Area.Electronics, request, CancellationToken.None));
        var withPoint = await Assert.ThrowsAsync<ApiException>(() => availability.SetDayAsync(Area.Intercom, request, CancellationToken.None, point));
        var rangeNoPoint = await Assert.ThrowsAsync<ApiException>(() => availability.ApplyRangeAsync(Area.Electronics,
            new ApplyRangeRequest(D(1), D(2), [1, 2], [new TimeBlockDto("08:00", "12:00")], true), CancellationToken.None));
        var readNoPoint = await Assert.ThrowsAsync<ApiException>(() => availability.GetAsync(Area.Electronics, CancellationToken.None));

        Assert.All(new[] { noPoint, withPoint, rangeNoPoint, readNoPoint }, e => Assert.Equal("PUNTO_INVALIDO", e.Code));
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<FltDbContext>().AvailabilityBlocks.CountAsync());
    }

    [Fact]
    public async Task The_availability_of_a_point_that_does_not_exist_is_a_404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var url = $"/v1/panel/pickup-points/{Guid.NewGuid()}/availability";

        foreach (var response in new[]
                 {
                     await AsSalesperson(client, HttpMethod.Get, url),
                     await AsSalesperson(client, HttpMethod.Put, url, new { date = D(1), blocks = new[] { Block("08:00", "12:00") } }),
                     await AsSalesperson(client, HttpMethod.Put, $"{url}/range", Range(1, 2, Block("08:00", "12:00"))),
                 })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(response));
        }
    }

    [Fact]
    public async Task The_availability_of_an_inactive_point_can_still_be_prepared()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client, active: false);

        Assert.Equal(HttpStatusCode.OK, (await Publish(client, point, 2, Block("09:00", "11:00"))).StatusCode);
        Assert.Equal(["09:00-11:00"], await BlocksOf(client, point, 2));
        Assert.Empty(await PublicPointIds(client)); // pero el cliente no lo ve
    }

    [Fact]
    public async Task Hours_of_a_point_follow_the_same_rules_as_intercom()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);

        var overlap = await Publish(client, point, 2, Block("08:00", "12:00"), Block("11:00", "15:00"));
        var backwards = await Publish(client, point, 2, Block("12:00", "08:00"));
        var past = await Publish(client, point, -1, Block("08:00", "12:00"));

        Assert.Equal("BLOQUES_CRUZADOS", await Code(overlap));
        Assert.Equal("HORA_FINAL_INVALIDA", await Code(backwards));
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(past));
        Assert.Empty(await BlocksOf(client, point, 2));
    }

    [Fact]
    public async Task The_availability_of_a_point_is_for_salesperson_and_administrator_but_not_the_technician()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var point = await CreatePoint(client);
        var url = $"/v1/panel/pickup-points/{point}/availability";
        var put = new { date = D(1), blocks = new[] { Block("08:00", "12:00") } };

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, url))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Put, url, body: put))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Get, url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Put, url, put)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Put, $"{url}/range", Range(1, 2, Block("08:00", "12:00")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsSalesperson(client, HttpMethod.Get, url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsSalesperson(client, HttpMethod.Put, url, put)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(client, HttpMethod.Get, url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(client, HttpMethod.Put, $"{url}/range", Range(1, 2, Block("08:00", "12:00")))).StatusCode);
    }
}
