using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Availability;

/// <summary>DIS-01, DIS-02 y DIS-04: las horas que publica cada área. Hoy en las pruebas es martes 10 de marzo de 2026 (Santo Domingo).</summary>
public class AvailabilityTests
{
    private const string Intercom = "/v1/panel/availability/intercom";
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static string D(int offset) => Today.AddDays(offset).ToString("yyyy-MM-dd");

    private static object Block(string start, string end) => new { start, end };

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? role = "Technician", object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null) request.Headers.Add(TestAuthHandler.RoleHeader, role);
        if (body is not null) request.Content = JsonContent.Create(body);
        return client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string> Code(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString()!;

    private static Task<HttpResponseMessage> SetDay(HttpClient client, int offset, params object[] blocks)
        => Send(client, HttpMethod.Put, Intercom, body: new { date = D(offset), blocks });

    private static async Task<string[]> BlocksOf(HttpClient client, int offset, string area = Intercom)
    {
        var calendar = await Json(await Send(client, HttpMethod.Get, area));
        var day = calendar.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == D(offset));
        return day.GetProperty("blocks").EnumerateArray().Select(b => $"{b.GetProperty("start").GetString()}-{b.GetProperty("end").GetString()}").ToArray();
    }

    // --- DIS-02: el calendario cubre 14 días ---------------------------------------------------------

    [Fact]
    public async Task DIS_02_the_calendar_is_today_and_the_13_days_after_with_every_day_closed_at_first()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Get, Intercom);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var calendar = await Json(response);
        Assert.Equal(D(0), calendar.GetProperty("from").GetString());
        Assert.Equal(D(13), calendar.GetProperty("to").GetString());
        var days = calendar.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(14, days.Count);
        Assert.Equal(Enumerable.Range(0, 14).Select(D), days.Select(d => d.GetProperty("date").GetString()));
        Assert.All(days, d => Assert.Empty(d.GetProperty("blocks").EnumerateArray()));
    }

    [Fact]
    public async Task DIS_02_the_calendar_uses_the_date_in_Santo_Domingo_and_moves_with_the_clock()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        // 02:00 UTC del 11 de marzo ya es 22:00 del 10 en Santo Domingo: hoy sigue siendo el 10.
        factory.Clock.Set(new DateTimeOffset(2026, 3, 11, 2, 0, 0, TimeSpan.Zero));
        Assert.Equal(D(0), (await Json(await Send(client, HttpMethod.Get, Intercom))).GetProperty("from").GetString());

        factory.Clock.Set(new DateTimeOffset(2026, 3, 11, 5, 0, 0, TimeSpan.Zero)); // 01:00 del 11
        Assert.Equal(D(1), (await Json(await Send(client, HttpMethod.Get, Intercom))).GetProperty("from").GetString());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(14)]
    [InlineData(40)]
    public async Task DIS_02_a_day_in_the_past_or_after_the_13th_is_rejected_and_changes_nothing(int offset)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await SetDay(client, offset, Block("08:00", "12:00"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task DIS_02_today_and_the_13th_day_are_allowed(int offset)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await SetDay(client, offset, Block("08:00", "12:00"))).StatusCode);
        Assert.Equal(["08:00-12:00"], await BlocksOf(client, offset));
    }

    [Theory]
    [InlineData("")]
    [InlineData("mañana")]
    [InlineData("2026-13-45")]
    public async Task DIS_02_a_date_that_is_not_a_date_is_a_bad_request(string date)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, Intercom, body: new { date, blocks = new[] { Block("08:00", "12:00") } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(await Code(response), new[] { "FECHA_FUERA_DE_RANGO", "SOLICITUD_INVALIDA" });
    }

    // --- DIS-01: varios bloques por día, sin cruces ---------------------------------------------------

    [Fact]
    public async Task DIS_01_several_blocks_in_a_day_are_saved_and_listed_in_order()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await SetDay(client, 2, Block("13:00", "17:00"), Block("08:00", "12:00"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["08:00-12:00", "13:00-17:00"], await BlocksOf(client, 2));
    }

    [Fact]
    public async Task DIS_01_publishing_a_day_replaces_what_it_had_and_an_empty_list_closes_it()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 2, Block("08:00", "12:00"), Block("13:00", "17:00"));

        await SetDay(client, 2, Block("09:00", "10:00"));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, 2));

        await SetDay(client, 2);
        Assert.Empty(await BlocksOf(client, 2));
    }

    [Fact]
    public async Task DIS_01_8_to_12_and_11_to_3_pm_are_rejected_for_overlapping_and_nothing_changes()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 2, Block("09:00", "10:00"));

        var response = await SetDay(client, 2, Block("08:00", "12:00"), Block("11:00", "15:00"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BLOQUES_CRUZADOS", await Code(response));
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, 2));
    }

    [Theory]
    [InlineData("12:00", "12:00")]
    [InlineData("12:00", "08:00")]
    [InlineData("15:00", "03:00")]
    public async Task DIS_01_an_end_that_is_not_after_the_start_is_rejected(string start, string end)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await SetDay(client, 2, Block(start, end));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("HORA_FINAL_INVALIDA", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    [Theory]
    [InlineData(null, "12:00")]
    [InlineData("08:00", null)]
    [InlineData("8 de la mañana", "12:00")]
    [InlineData("25:00", "26:00")]
    public async Task DIS_01_a_time_that_is_missing_or_not_a_time_is_rejected(string? start, string? end)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await SetDay(client, 2, new { start, end });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BLOQUE_INVALIDO", await Code(response));
    }

    [Fact]
    public async Task DIS_01_blocks_that_touch_are_allowed()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await SetDay(client, 2, Block("08:00", "12:00"), Block("12:00", "17:00"))).StatusCode);
    }

    // --- DIS-04: horas para un rango -------------------------------------------------------------------

    private static object Range(int from, int to, int[] weekdays, params object[] blocks) => new { from = D(from), to = D(to), weekdays, blocks };

    [Fact]
    public async Task DIS_04_a_range_without_sundays_changes_7_days_and_leaves_the_sunday_as_it_was()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        // Hoy es martes 10: el rango va del lunes 16 (día 6) al lunes 23 (día 13) y el domingo es el 22 (día 12).
        await SetDay(client, 12, Block("10:00", "11:00"));

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(6, 13, [1, 2, 3, 4, 5, 6], Block("08:00", "17:00")));

        // El domingo tenía horas y no está en el rango: no pide confirmar por él.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await Json(response);
        Assert.Equal(7, result.GetProperty("daysChanged").GetInt32());
        foreach (var offset in new[] { 6, 7, 8, 9, 10, 11, 13 })
            Assert.Equal(["08:00-17:00"], await BlocksOf(client, offset));
        Assert.Equal(["10:00-11:00"], await BlocksOf(client, 12));
    }

    [Fact]
    public async Task DIS_04_the_answer_carries_the_calendar_already_updated()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var result = await Json(await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(1, 3, [0, 1, 2, 3, 4, 5, 6], Block("08:00", "12:00"))));

        var days = result.GetProperty("availability").GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(14, days.Count);
        Assert.Equal(3, days.Count(d => d.GetProperty("blocks").GetArrayLength() == 1));
    }

    [Fact]
    public async Task DIS_04_replacing_existing_hours_asks_to_confirm_with_the_numbers_and_changes_nothing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 2, Block("09:00", "10:00"));

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(1, 4, [0, 1, 2, 3, 4, 5, 6], Block("08:00", "17:00")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await Json(response);
        Assert.Equal("CONFIRMACION_REQUERIDA", error.GetProperty("code").GetString());
        Assert.Equal(4, error.GetProperty("data").GetProperty("daysChanged").GetInt32());
        Assert.Equal(1, error.GetProperty("data").GetProperty("daysWithHours").GetInt32());
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, 2));
        Assert.Empty(await BlocksOf(client, 1));
    }

    [Fact]
    public async Task DIS_04_with_confirmation_it_replaces_them()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 2, Block("09:00", "10:00"));

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range",
            body: new { from = D(1), to = D(4), weekdays = new[] { 0, 1, 2, 3, 4, 5, 6 }, blocks = new[] { Block("08:00", "17:00") }, confirmReplace = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["08:00-17:00"], await BlocksOf(client, 2));
    }

    [Fact]
    public async Task DIS_04_closing_a_range_with_no_blocks_removes_the_hours_after_confirming()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 2, Block("09:00", "10:00"));
        var body = new { from = D(2), to = D(3), weekdays = new[] { 0, 1, 2, 3, 4, 5, 6 }, blocks = Array.Empty<object>(), confirmReplace = true };

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await BlocksOf(client, 2));
    }

    [Fact]
    public async Task DIS_04_a_range_with_blocks_that_overlap_is_rejected_and_changes_nothing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(1, 3, [1, 2, 3, 4, 5, 6, 0], Block("08:00", "12:00"), Block("11:00", "15:00")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BLOQUES_CRUZADOS", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    [Theory]
    [InlineData(5, 2)] // al revés
    public async Task DIS_04_a_range_that_runs_backwards_is_rejected(int from, int to)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(from, to, [0, 1, 2, 3, 4, 5, 6], Block("08:00", "12:00")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("RANGO_INVALIDO", await Code(response));
    }

    [Fact]
    public async Task DIS_04_without_weekdays_or_with_no_matching_day_it_is_rejected()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var none = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(1, 5, [], Block("08:00", "12:00")));
        var noMatch = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(0, 0, [0], Block("08:00", "12:00"))); // hoy es martes

        Assert.Equal("RANGO_INVALIDO", await Code(none));
        Assert.Equal("RANGO_INVALIDO", await Code(noMatch));
        var invalidDay = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(1, 5, [7], Block("08:00", "12:00")));
        Assert.Equal("RANGO_INVALIDO", await Code(invalidDay));
        Assert.Equal(0, await Count(factory));
    }

    [Theory]
    [InlineData(-1, 3)]
    [InlineData(2, 14)]
    public async Task DIS_04_a_range_that_leaves_the_14_days_is_rejected(int from, int to)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Range(from, to, [0, 1, 2, 3, 4, 5, 6], Block("08:00", "12:00")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    // --- DIS-06: días elegidos uno por uno (lista Dates) ----------------------------------------------

    private static object Picked(int[] offsets, bool? confirm = null, params object[] blocks)
        => new { dates = offsets.Select(D).ToArray(), blocks, confirmReplace = confirm };

    [Fact]
    public async Task DIS_06_hours_for_three_skipped_dates_change_only_those_three()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([1, 3, 5], null, Block("08:00", "12:00")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, (await Json(response)).GetProperty("daysChanged").GetInt32());
        foreach (var offset in new[] { 1, 3, 5 }) Assert.Equal(["08:00-12:00"], await BlocksOf(client, offset));
        foreach (var offset in new[] { 0, 2, 4, 6 }) Assert.Empty(await BlocksOf(client, offset));
        Assert.Equal(3, await Count(factory));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(14)]
    public async Task DIS_06_a_date_outside_the_14_days_is_rejected_and_changes_nothing(int outside)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([1, outside], null, Block("08:00", "12:00")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FECHA_FUERA_DE_RANGO", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    [Fact]
    public async Task DIS_06_a_repeated_date_or_an_empty_list_is_rejected_and_changes_nothing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var repeated = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([2, 2], null, Block("08:00", "12:00")));
        var empty = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([], null, Block("08:00", "12:00")));

        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal("RANGO_INVALIDO", await Code(repeated));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("RANGO_INVALIDO", await Code(empty));
        Assert.Equal(0, await Count(factory));
    }

    [Fact]
    public async Task DIS_06_mixing_dates_with_a_from_to_range_is_rejected()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Put, $"{Intercom}/range",
            body: new { dates = new[] { D(1) }, from = D(1), to = D(3), weekdays = new[] { 1, 2, 3 }, blocks = new[] { Block("08:00", "12:00") } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
        Assert.Equal(0, await Count(factory));
    }

    [Fact]
    public async Task DIS_06_a_date_with_hours_asks_to_confirm_with_the_count_and_changes_nothing_until_confirmed()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await SetDay(client, 3, Block("09:00", "10:00"));

        var ask = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([1, 3, 5], null, Block("08:00", "17:00")));

        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var error = await Json(ask);
        Assert.Equal("CONFIRMACION_REQUERIDA", error.GetProperty("code").GetString());
        Assert.Equal(3, error.GetProperty("data").GetProperty("daysChanged").GetInt32());
        Assert.Equal(1, error.GetProperty("data").GetProperty("daysWithHours").GetInt32());
        Assert.Equal(["09:00-10:00"], await BlocksOf(client, 3));
        Assert.Empty(await BlocksOf(client, 1));

        var confirmed = await Send(client, HttpMethod.Put, $"{Intercom}/range", body: Picked([1, 3, 5], true, Block("08:00", "17:00")));

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        foreach (var offset in new[] { 1, 3, 5 }) Assert.Equal(["08:00-17:00"], await BlocksOf(client, offset));
    }

    // --- permisos ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Intercom_is_for_technician_and_administrator_only()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(client, HttpMethod.Get, Intercom, role: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(client, HttpMethod.Put, Intercom, role: null, body: new { date = D(1), blocks = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, HttpMethod.Get, Intercom, "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, HttpMethod.Put, $"{Intercom}/range", "Salesperson", Range(1, 2, [1], Block("08:00", "12:00")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, HttpMethod.Get, Intercom, "Administrator")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, HttpMethod.Get, Intercom, "Technician")).StatusCode);
    }

    [Fact]
    public async Task An_area_that_does_not_exist_is_a_404_with_its_fixed_code()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await Send(client, HttpMethod.Get, "/v1/panel/availability/otra");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<int> Count(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().AvailabilityBlocks.CountAsync();
    }
}
