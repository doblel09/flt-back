using Flt.Infrastructure.Identidad;
using Flt.Infrastructure.Persistencia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Migraciones;

/// <summary>BAS-02: las migraciones se aplican sobre un PostgreSQL vacío, cada contexto en su schema. Necesita Docker.</summary>
[Trait("Categoria", "Postgres")]
public class MigracionesPostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private FltDbContext NuevoFlt() => new(new DbContextOptionsBuilder<FltDbContext>()
        .UseNpgsql(_postgres.GetConnectionString(), FltDbContext.ConfigurarNpgsql).Options);

    private FltIdentityDbContext NuevoIdentity() => new(new DbContextOptionsBuilder<FltIdentityDbContext>()
        .UseNpgsql(_postgres.GetConnectionString(), FltIdentityDbContext.ConfigurarNpgsql).Options);

    private async Task<List<string>> Consultar(string sql)
    {
        await using var conexion = new NpgsqlConnection(_postgres.GetConnectionString());
        await conexion.OpenAsync();
        await using var comando = new NpgsqlCommand(sql, conexion);
        await using var lector = await comando.ExecuteReaderAsync();
        var filas = new List<string>();
        while (await lector.ReadAsync()) filas.Add(lector.GetString(0));
        return filas;
    }

    [Fact]
    public async Task Las_migraciones_de_negocio_se_aplican_a_una_base_vacia_sin_errores()
    {
        await using var db = NuevoFlt();

        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Las_migraciones_de_identity_se_aplican_a_una_base_vacia_sin_errores()
    {
        await using var db = NuevoIdentity();

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Identity_vive_en_su_propio_schema_con_su_propio_historial()
    {
        await using (var identity = NuevoIdentity()) await identity.Database.MigrateAsync();
        await using (var flt = NuevoFlt()) await flt.Database.MigrateAsync();

        Assert.Contains("identity", await Consultar("SELECT schema_name FROM information_schema.schemata"));
        Assert.Equal(["identity.__EFMigrationsHistory", "public.__EFMigrationsHistory"],
            await Consultar("SELECT table_schema || '.' || table_name FROM information_schema.tables " +
                            "WHERE table_name = '__EFMigrationsHistory' ORDER BY 1"));
        // Cada historial guarda solo las migraciones de su contexto.
        Assert.Single(await Consultar("SELECT \"MigrationId\" FROM identity.\"__EFMigrationsHistory\""));
        Assert.Single(await Consultar("SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\""));
    }
}

/// <summary>
/// BAS-02 de punta a punta: la API real, arrancada con PostgreSQL vacío, crea la base sola.
/// Ojo: este proyecto de pruebas arrastra más paquetes de EF que la API, así que no detecta
/// ensamblados desalineados. De eso se encarga la guarda de Program.cs (falla si un contexto no tiene
/// migraciones aplicadas) y se ve en el arranque de los contenedores.
/// </summary>
[Trait("Categoria", "Postgres")]
public class ArranqueConPostgresTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task La_api_aplica_las_migraciones_de_ambos_contextos_al_iniciar_y_responde_200()
    {
        using var factory = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Flt", _postgres.GetConnectionString());
            b.UseSetting("Database:MigrarAlIniciar", "true");
        });
        using var client = factory.CreateClient();

        var respuesta = await client.GetAsync("/v1/salud");

        Assert.Equal(System.Net.HttpStatusCode.OK, respuesta.StatusCode);
        using var scope = factory.Services.CreateScope();
        foreach (var db in new DbContext[]
                 {
                     scope.ServiceProvider.GetRequiredService<FltDbContext>(),
                     scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>(),
                 })
        {
            Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }
    }
}
