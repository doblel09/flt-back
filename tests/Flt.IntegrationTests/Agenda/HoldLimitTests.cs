using System.Net;
using Flt.Domain.Agenda;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Agenda;

/// <summary>028.9, END-07: un visitante no puede acaparar horas. Hasta 2 apartados vigentes por área; cambiar de hora no suma.</summary>
public class HoldLimitTests : AgendaTestBase
{
    private const string Message = "Ya tienes 2 horas apartadas. Termina tu solicitud con una de ellas o espera a que se libere una.";

    // La cookie del visitante es Secure por omisión y las pruebas usan http: sin esto cada petición sería otro visitante.
    private static async Task<Api> CreateWithSession()
    {
        var api = await Create(configure: s => s["Auth:SecureCookies"] = "false");
        await Publish(api.Client, Tomorrow, ("08:00", "18:30"));
        return api;
    }

    private static async Task<Guid> HoldId(HttpResponseMessage response) => Guid.Parse((await Json(response)).GetProperty("id").GetString()!);

    private static Task<int> Holds(Api api) => Read(api, db => db.SlotHolds.CountAsync());

    [Fact]
    public async Task END_07_a_third_hold_in_the_same_area_is_a_429_with_a_fixed_code_and_message()
    {
        using var api = await CreateWithSession();
        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "08:00")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "11:00")).StatusCode);

        var third = await Hold(api.Client, Tomorrow, "14:00");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        var body = await Json(third);
        Assert.Equal("APARTADOS_MAXIMOS", body.GetProperty("code").GetString());
        Assert.Equal(Message, body.GetProperty("message").GetString());
        Assert.Equal(2, await Holds(api));
    }

    [Fact]
    public async Task END_07_changing_the_hour_replaces_the_hold_and_does_not_add_up()
    {
        using var api = await CreateWithSession();
        var first = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        var second = await HoldId(await Hold(api.Client, Tomorrow, "11:00"));

        var changed = await Hold(api.Client, Tomorrow, "14:00", replace: second);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(2, await Holds(api));
        var ids = await Read(api, db => db.SlotHolds.Select(h => h.Id).ToListAsync());
        Assert.Contains(first, ids);
        Assert.DoesNotContain(second, ids);
    }

    [Fact]
    public async Task END_07_after_changing_hours_the_third_distinct_hold_is_still_refused()
    {
        using var api = await CreateWithSession();
        await Hold(api.Client, Tomorrow, "08:00");
        var second = await HoldId(await Hold(api.Client, Tomorrow, "11:00"));
        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "14:00", replace: second)).StatusCode);

        var third = await Hold(api.Client, Tomorrow, "17:00");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal(2, await Holds(api));
    }

    [Fact]
    public async Task END_07_another_visitor_is_not_affected()
    {
        using var api = await CreateWithSession();
        await Hold(api.Client, Tomorrow, "08:00");
        await Hold(api.Client, Tomorrow, "11:00");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Hold(api.Client, Tomorrow, "14:00")).StatusCode);

        var other = await Hold(api.Factory.CreateClient(), Tomorrow, "14:00");

        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task END_07_expired_holds_do_not_count()
    {
        using var api = await CreateWithSession();
        await Hold(api.Client, Tomorrow, "08:00");
        await Hold(api.Client, Tomorrow, "11:00");

        api.Factory.Clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "14:00")).StatusCode);
    }

    [Fact]
    public async Task END_07_releasing_a_hold_frees_a_place()
    {
        using var api = await CreateWithSession();
        var first = await HoldId(await Hold(api.Client, Tomorrow, "08:00"));
        await Hold(api.Client, Tomorrow, "11:00");

        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"/v1/visits/holds/{first}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Hold(api.Client, Tomorrow, "14:00")).StatusCode);
    }

}
