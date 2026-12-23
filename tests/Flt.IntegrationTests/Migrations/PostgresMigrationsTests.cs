using Flt.IntegrationTests.Support;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flt.IntegrationTests.Migrations;

/// <summary>BAS-02: las migraciones se aplican sobre un PostgreSQL vacío, cada contexto en su schema. Necesita Docker.</summary>
[Trait("Category", "Postgres")]
public class PostgresMigrationsTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private FltDbContext NewFltContext() => new(new DbContextOptionsBuilder<FltDbContext>()
        .UseNpgsql(_postgres.GetConnectionString(), FltDbContext.ConfigureNpgsql).Options);

    private FltIdentityDbContext NewIdentityContext() => new(new DbContextOptionsBuilder<FltIdentityDbContext>()
        .UseNpgsql(_postgres.GetConnectionString(), FltIdentityDbContext.ConfigureNpgsql).Options);

    private async Task<List<string>> Query(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }

    [Fact]
    public async Task Business_migrations_apply_to_an_empty_database_without_errors()
    {
        await using var db = NewFltContext();

        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Identity_migrations_apply_to_an_empty_database_without_errors()
    {
        await using var db = NewIdentityContext();

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Identity_lives_in_its_own_schema_with_its_own_history()
    {
        await using (var identity = NewIdentityContext()) await identity.Database.MigrateAsync();
        await using (var flt = NewFltContext()) await flt.Database.MigrateAsync();

        Assert.Contains("identity", await Query("SELECT schema_name FROM information_schema.schemata"));
        Assert.Equal(["identity.__EFMigrationsHistory", "public.__EFMigrationsHistory"],
            await Query("SELECT table_schema || '.' || table_name FROM information_schema.tables " +
                        "WHERE table_name = '__EFMigrationsHistory' ORDER BY 1"));
        // Cada historial guarda solo las migraciones de su contexto.
        var identityMigrations = await Query("SELECT \"MigrationId\" FROM identity.\"__EFMigrationsHistory\"");
        var businessMigrations = await Query("SELECT \"MigrationId\" FROM public.\"__EFMigrationsHistory\"");
        Assert.Contains(identityMigrations, m => m.EndsWith("_AddIdentityTables"));
        Assert.DoesNotContain(businessMigrations, m => m.EndsWith("_AddIdentityTables"));
    }

    [Fact]
    public async Task Identity_tables_live_only_in_the_identity_schema()
    {
        await using (var identity = NewIdentityContext()) await identity.Database.MigrateAsync();
        await using (var flt = NewFltContext()) await flt.Database.MigrateAsync();

        var identityTables = await Query("SELECT table_name FROM information_schema.tables WHERE table_schema = 'identity' ORDER BY 1");
        Assert.Contains("Users", identityTables);
        Assert.Contains("Roles", identityTables);
        Assert.Contains("UserRoles", identityTables);
        Assert.Contains("Sessions", identityTables);
        // En `public` no cae ninguna tabla de Identity: solo el historial y las tablas del negocio.
        Assert.Equal(["Appointments", "AuditEntries", "AvailabilityBlocks", "BankAccounts", "Brands", "BusinessProfiles", "Customers", "Files", "InvoiceLines", "Invoices", "OrderLines", "OrderNotes", "Orders", "OutgoingEmails", "PaymentProofs", "Payments", "PickupBookings", "PickupPoints", "Products", "RepairRequests", "ServiceRates", "SlotHolds", "Warranties", "__EFMigrationsHistory"],
            await Query("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' ORDER BY 1"));
    }
}

/// <summary>
/// BAS-02 de punta a punta: la API real, arrancada con PostgreSQL vacío, crea la base sola.
/// Ojo: este proyecto de pruebas arrastra más paquetes de EF que la API, así que no detecta
/// ensamblados desalineados. De eso se encarga la guarda de Program.cs (falla si un contexto no tiene
/// migraciones aplicadas) y se ve en el arranque de los contenedores.
/// </summary>
[Trait("Category", "Postgres")]
public class PostgresStartupTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task The_api_applies_both_contexts_migrations_creates_the_initial_users_and_returns_200()
    {
        using var factory = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Flt", _postgres.GetConnectionString());
            b.UseSetting("Database:MigrateOnStartup", "true");
            b.UseSetting("InitialUsers:Administrator:Email", ApiFactory.AdministratorEmail);
            b.UseSetting("InitialUsers:Technician:Email", ApiFactory.TechnicianEmail);
            b.UseSetting("InitialUsers:Salesperson:Email", ApiFactory.SalespersonEmail);
            b.UseSetting("InitialUsers:DefaultPassword", ApiFactory.DefaultPassword);
            ApiFactory.UseStorage(b);
            b.UseSetting("Auth:SigningKey", ApiFactory.SigningKey);
            b.UseSetting("Web:BaseUrl", "https://www.flt.example");
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/health");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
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

        // USR-05 de punta a punta: la API creó los tres usuarios al iniciar, con su rol.
        var users = await scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>().Users.AsNoTracking().ToListAsync();
        Assert.Equal(3, users.Count);
        Assert.Equal(
            [Flt.Domain.Role.Administrator, Flt.Domain.Role.Technician, Flt.Domain.Role.Salesperson],
            users.Select(u => u.Role).Order().ToArray());

        // 007 de punta a punta: con PostgreSQL real, la API sembró las tres marcas y los registros únicos, una sola vez.
        var brands = await client.GetStringAsync("/v1/brands");
        Assert.Contains("Kocom", brands);
        Assert.Contains("Golmar", brands);
        Assert.Contains("Commax", brands);
        var flt = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        Assert.Equal(1, await flt.ServiceRates.CountAsync());
        Assert.Equal(1, await flt.BusinessProfiles.CountAsync());
    }
}
