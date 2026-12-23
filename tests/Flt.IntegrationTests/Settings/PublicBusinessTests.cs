using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Settings;

/// <summary>GET /v1/negocio: los datos públicos del negocio para el sitio (017). Nunca la dirección ni el punto de partida.</summary>
public class PublicBusinessTests : SettingsTestBase
{
    [Fact]
    public async Task Anyone_can_read_it_without_a_session_and_unset_fields_come_empty()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/negocio");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("FLT Technologies", body.GetProperty("name").GetString());
        Assert.Equal("Santo Domingo Este", body.GetProperty("city").GetString());
        foreach (var field in new[] { "phone", "whatsApp", "email" })
            Assert.Equal("", body.GetProperty(field).GetString());
    }

    [Fact]
    public async Task It_shows_what_the_administrator_wrote_but_never_the_address_or_the_start_point()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/business",
            new { name = "FLT Technologies", email = "ventas@flt.example", phone = "809-555-0100", whatsApp = "+1 809 555 0101", invoiceAddress = "Calle Secreta 99, Santo Domingo Este" });
        await AsAdmin(client, HttpMethod.Put, "/v1/panel/rates", ValidRates(lat: 18.123456, lng: -69.654321));

        var response = await client.GetAsync("/v1/negocio");

        var text = await response.Content.ReadAsStringAsync();
        var body = await Json(response);
        Assert.Equal("ventas@flt.example", body.GetProperty("email").GetString());
        Assert.Equal("809-555-0100", body.GetProperty("phone").GetString());
        Assert.Equal("+1 809 555 0101", body.GetProperty("whatsApp").GetString());
        Assert.DoesNotContain("Secreta", text);
        Assert.DoesNotContain("invoiceAddress", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("18.1234", text);
        Assert.DoesNotContain("69.6543", text);
        Assert.Equal(["city", "email", "name", "phone", "whatsApp"], body.EnumerateObject().Select(p => p.Name).Order().ToArray());
    }
}
