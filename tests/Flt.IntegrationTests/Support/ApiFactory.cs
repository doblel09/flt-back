using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// API con SQLite en memoria y una base nueva por instancia (una por prueba).
/// No se usa el proveedor InMemory de EF Core. Trae un esquema de autenticación de prueba
/// y rutas de ejemplo para probar las políticas.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string AdministratorEmail = "admin@flt.example";
    public const string TechnicianEmail = "tecnico@flt.example";
    public const string SalespersonEmail = "ventas@flt.example";
    public const string DefaultPassword = "Clave-Larga-Segura-91!";

    private readonly SqliteConnection _connection;
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["ConnectionStrings:Flt"] = "Host=unused",
        ["Database:MigrateOnStartup"] = "false",
        ["Cors:Origins:0"] = "http://localhost:3000",
        ["InitialUsers:Administrator:Email"] = AdministratorEmail,
        ["InitialUsers:Technician:Email"] = TechnicianEmail,
        ["InitialUsers:Salesperson:Email"] = SalespersonEmail,
        ["InitialUsers:DefaultPassword"] = DefaultPassword,
    };

    /// <param name="databaseDown">Simula la base caída: apunta a un archivo que no existe, solo lectura.</param>
    /// <param name="configure">Permite cambiar o quitar valores de configuración (null los quita).</param>
    public ApiFactory(bool databaseDown = false, Action<Dictionary<string, string?>>? configure = null)
    {
        configure?.Invoke(_settings);

        _connection = new SqliteConnection(databaseDown
            ? $"Data Source={Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "does-not-exist.db")};Mode=ReadOnly"
            : "Data Source=:memory:");

        if (!databaseDown)
        {
            _connection.Open(); // la base en memoria vive mientras la conexión siga abierta
            using var flt = new FltDbContext(new DbContextOptionsBuilder<FltDbContext>().UseSqlite(_connection).Options);
            flt.GetService<IRelationalDatabaseCreator>().CreateTables();
            using var identity = new FltIdentityDbContext(new DbContextOptionsBuilder<FltIdentityDbContext>().UseSqlite(_connection).Options);
            identity.GetService<IRelationalDatabaseCreator>().CreateTables();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting llega antes de que Program lea la configuración; ConfigureAppConfiguration llegaría tarde.
        foreach (var (key, value) in _settings)
            if (value is not null) builder.UseSetting(key, value);

        builder.ConfigureServices(services =>
        {
            foreach (var descriptor in services.Where(IsFltContext).ToList())
                services.Remove(descriptor);
            services.AddDbContext<FltDbContext>(o => o.UseSqlite(_connection));
            services.AddDbContext<FltIdentityDbContext>(o => o.UseSqlite(_connection));

            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly);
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
