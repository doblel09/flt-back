using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// API con SQLite en memoria y una base nueva por instancia (una por prueba).
/// No se usa el proveedor InMemory de EF Core.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    /// <param name="databaseDown">Simula la base caída: apunta a un archivo que no existe, solo lectura.</param>
    public ApiFactory(bool databaseDown = false)
    {
        _connection = new SqliteConnection(databaseDown
            ? $"Data Source={Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "does-not-exist.db")};Mode=ReadOnly"
            : "Data Source=:memory:");

        if (!databaseDown)
        {
            _connection.Open(); // la base en memoria vive mientras la conexión siga abierta
            var options = new DbContextOptionsBuilder<FltDbContext>().UseSqlite(_connection).Options;
            using var db = new FltDbContext(options);
            db.Database.EnsureCreated();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting llega antes de que Program lea la configuración; ConfigureAppConfiguration llegaría tarde.
        builder.UseSetting("ConnectionStrings:Flt", "Host=unused");
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("Cors:Origins:0", "http://localhost:3000");
        builder.ConfigureServices(services =>
        {
            foreach (var descriptor in services.Where(IsFltContext).ToList())
                services.Remove(descriptor);
            services.AddDbContext<FltDbContext>(o => o.UseSqlite(_connection));
            services.AddDbContext<FltIdentityDbContext>(o => o.UseSqlite(_connection));
        });
    }

    private static bool IsFltContext(ServiceDescriptor d)
        => d.ServiceType == typeof(FltDbContext) || d.ServiceType == typeof(FltIdentityDbContext)
           || (d.ServiceType.IsGenericType
               && d.ServiceType.GenericTypeArguments.Any(t => t == typeof(FltDbContext) || t == typeof(FltIdentityDbContext)));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}
