using Flt.Application.Common;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Flt.Infrastructure.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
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
    public const string SigningKey = "clave-de-firma-solo-para-pruebas-0123456789-abcdefghij";

    /// <summary>La configuración de almacenamiento que la API exige para arrancar (las pruebas con PostgreSQL arman su propio host).</summary>
    public static void UseStorage(IWebHostBuilder builder)
    {
        builder.UseSetting("Storage:Endpoint", "http://garage.test:3900");
        builder.UseSetting("Storage:AccessKey", "test-access-key");
        builder.UseSetting("Storage:SecretKey", "test-secret-key");
        builder.UseSetting("Storage:OrphanCleanupEnabled", "false");
        builder.UseSetting("Privacy:ErasureEnabled", "false");
        builder.UseSetting("Store:ReleaseEnabled", "false");
        builder.UseSetting("Drafts:CleanupEnabled", "false");
        builder.UseSetting("Notices:SenderEnabled", "false");
    }

    private readonly SqliteConnection _connection;
    private readonly bool _useTestAuthentication;

    /// <summary>Reloj de la API: las pruebas lo adelantan para vencer tokens y bloqueos sin esperar.</summary>
    public TestClock Clock { get; } = new();
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["ConnectionStrings:Flt"] = "Host=unused",
        ["Database:MigrateOnStartup"] = "false",
        ["Cors:Origins:0"] = "http://localhost:3000",
        ["InitialUsers:Administrator:Email"] = AdministratorEmail,
        ["InitialUsers:Technician:Email"] = TechnicianEmail,
        ["InitialUsers:Salesperson:Email"] = SalespersonEmail,
        ["InitialUsers:DefaultPassword"] = DefaultPassword,
        ["Auth:SigningKey"] = SigningKey,
        ["Auth:SessionCleanup:Enabled"] = "false",
        ["Emails:Dispatch:Enabled"] = "false",
        ["Web:BaseUrl"] = "https://www.flt.example",
        ["Storage:Endpoint"] = "http://garage.test:3900",
        ["Storage:AccessKey"] = "test-access-key",
        ["Storage:SecretKey"] = "test-secret-key",
        ["Storage:OrphanCleanupEnabled"] = "false",
        ["Privacy:ErasureEnabled"] = "false",
        ["Store:ReleaseEnabled"] = "false",
        ["Drafts:CleanupEnabled"] = "false",
        ["Notices:SenderEnabled"] = "false",
        // TAR-09: sin cookie ni IP, las pruebas son "un solo visitante"; los límites reales se prueban fijando su propio valor.
        ["Travel:Limits:PerSession"] = "1000",
        ["Travel:Limits:PerIp"] = "1000",
    };

    private readonly Action<IServiceCollection>? _configureServices;

    /// <param name="databaseDown">Simula la base caída: apunta a un archivo que no existe, solo lectura.</param>
    /// <param name="configure">Permite cambiar o quitar valores de configuración (null los quita).</param>
    /// <param name="useTestAuthentication">true: el esquema de prueba (cabecera X-Test-Role). false: el inicio de sesión real.</param>
    /// <param name="configureServices">Cambia servicios después de los de la API (por ejemplo, el envío de correos por uno falso).</param>
    /// <param name="seedIdentity">Datos de Identity que deben existir antes de que arranque el host (por ejemplo, para las tareas de fondo).</param>
    public ApiFactory(bool databaseDown = false, Action<Dictionary<string, string?>>? configure = null, bool useTestAuthentication = true,
        Action<FltIdentityDbContext, TestClock>? seedIdentity = null, Action<IServiceCollection>? configureServices = null)
    {
        _configureServices = configureServices;
        _useTestAuthentication = useTestAuthentication;
        configure?.Invoke(_settings);

        _connection = new SqliteConnection(databaseDown
            ? $"Data Source={Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "does-not-exist.db")};Mode=ReadOnly"
            : "Data Source=:memory:");

        if (!databaseDown)
        {
            _connection.Open(); // la base en memoria vive mientras la conexión siga abierta
            using var flt = new FltDbContext(new DbContextOptionsBuilder<FltDbContext>().UseSqlite(_connection).Options);
            flt.GetService<IRelationalDatabaseCreator>().CreateTables();
            SettingsSeeder.Seed(flt); // las marcas iniciales, como al arrancar la API
            using var identity = new FltIdentityDbContext(new DbContextOptionsBuilder<FltIdentityDbContext>().UseSqlite(_connection).Options);
            identity.GetService<IRelationalDatabaseCreator>().CreateTables();
            if (seedIdentity is not null)
            {
                seedIdentity(identity, Clock);
                identity.SaveChanges();
            }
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

            services.AddSingleton<IClock>(Clock);
            services.AddSingleton<IStartupFilter, TestRemoteAddressFilter>();
            if (_useTestAuthentication)
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly);
            _configureServices?.Invoke(services);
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
