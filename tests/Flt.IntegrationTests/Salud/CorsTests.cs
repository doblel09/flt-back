using Flt.IntegrationTests.Infraestructura;

namespace Flt.IntegrationTests.Salud;

/// <summary>El frontend vive en otro origen; solo los orígenes configurados pueden llamar a la API.</summary>
public class CorsTests
{
    private static async Task<HttpResponseMessage> PedirDesde(string origen)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "/v1/salud");
        peticion.Headers.Add("Origin", origen);
        return await client.SendAsync(peticion);
    }

    [Fact]
    public async Task Un_origen_permitido_recibe_la_cabecera_CORS()
    {
        var respuesta = await PedirDesde("http://localhost:3000");

        Assert.Equal("http://localhost:3000", respuesta.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Un_origen_desconocido_no_recibe_la_cabecera_CORS()
    {
        var respuesta = await PedirDesde("https://otro-sitio.example");

        Assert.False(respuesta.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
