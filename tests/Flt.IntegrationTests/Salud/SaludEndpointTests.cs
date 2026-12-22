using System.Net;
using System.Net.Http.Json;
using Flt.Application.Comun;
using Flt.Application.Salud;
using Flt.Infrastructure.Persistencia;
using Flt.IntegrationTests.Infraestructura;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Salud;

/// <summary>BAS-03: estado del servicio.</summary>
public class SaludEndpointTests
{
    [Fact]
    public async Task Con_la_base_encendida_y_sin_sesion_responde_200()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var respuesta = await client.GetAsync("/v1/salud");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var salud = await respuesta.Content.ReadFromJsonAsync<SaludDto>();
        Assert.Equal("ok", salud!.Estado);
        Assert.Equal(TimeSpan.FromHours(-4), salud.HoraSantoDomingo.Offset);
    }

    [Fact]
    public async Task Con_la_base_apagada_responde_503_con_codigo_fijo_y_mensaje_en_espanol()
    {
        using var factory = new ApiFactory(baseDeDatosApagada: true);
        using var client = factory.CreateClient();

        var respuesta = await client.GetAsync("/v1/salud");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        var error = await respuesta.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("BASE_DATOS_NO_DISPONIBLE", error!.Codigo);
        Assert.Contains("no está disponible", error.Mensaje);
    }

    [Fact]
    public void Cada_prueba_recibe_una_base_nueva()
    {
        using var a = new ApiFactory();
        using var b = new ApiFactory();
        using var scopeA = a.Services.CreateScope();
        using var scopeB = b.Services.CreateScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<FltDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<FltDbContext>();

        dbA.Database.ExecuteSqlRaw("CREATE TABLE marca_de_prueba (id INTEGER)");

        Assert.Equal(1, TablasMarca(dbA));
        Assert.Equal(0, TablasMarca(dbB));
    }

    private static int TablasMarca(FltDbContext db)
        => db.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE name = 'marca_de_prueba'")
            .AsEnumerable()
            .Single();
}
