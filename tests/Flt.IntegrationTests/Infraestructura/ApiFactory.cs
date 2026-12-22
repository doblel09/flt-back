using Flt.Infrastructure.Identidad;
using Flt.Infrastructure.Persistencia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Infraestructura;

/// <summary>
/// API con SQLite en memoria y una base nueva por instancia (una por prueba).
/// No se usa el proveedor InMemory de EF Core.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _conexion;

    /// <param name="baseDeDatosApagada">Simula la base caída: apunta a un archivo que no existe, solo lectura.</param>
    public ApiFactory(bool baseDeDatosApagada = false)
    {
        _conexion = new SqliteConnection(baseDeDatosApagada
            ? $"Data Source={Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "no-existe.db")};Mode=ReadOnly"
            : "Data Source=:memory:");

        if (!baseDeDatosApagada)
        {
            _conexion.Open(); // la base en memoria vive mientras la conexión siga abierta
            var opciones = new DbContextOptionsBuilder<FltDbContext>().UseSqlite(_conexion).Options;
            using var db = new FltDbContext(opciones);
            db.Database.EnsureCreated();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting llega antes de que Program lea la configuración; ConfigureAppConfiguration llegaría tarde.
        builder.UseSetting("ConnectionStrings:Flt", "Host=no-se-usa");
        builder.UseSetting("Database:MigrarAlIniciar", "false");
        builder.UseSetting("Cors:Origenes:0", "http://localhost:3000");
        builder.ConfigureServices(services =>
        {
            foreach (var d in services.Where(EsDeContextoFlt).ToList())
                services.Remove(d);
            services.AddDbContext<FltDbContext>(o => o.UseSqlite(_conexion));
            services.AddDbContext<FltIdentityDbContext>(o => o.UseSqlite(_conexion));
        });
    }

    private static bool EsDeContextoFlt(ServiceDescriptor d)
        => d.ServiceType == typeof(FltDbContext) || d.ServiceType == typeof(FltIdentityDbContext)
           || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Any(t => t == typeof(FltDbContext) || t == typeof(FltIdentityDbContext)));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _conexion.Dispose();
    }
}
