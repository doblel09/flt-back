using Flt.IntegrationTests.Support;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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

    private async Task Exec(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task REP_08_the_customer_migration_fills_the_phone_column_of_existing_customers_and_lets_empty_emails_repeat()
    {
        await using (var before = NewFltContext())
            await before.GetService<IMigrator>().MigrateAsync("20261223180658_AddPaymentProofs");
        await Exec("INSERT INTO public.\"Customers\" (\"Id\", \"Name\", \"Phone\", \"Email\", \"NormalizedEmail\") VALUES " +
                   "(gen_random_uuid(), 'Ana', '8095550100', 'ana@correo.com', 'ana@correo.com'), (gen_random_uuid(), 'Borrado', '', 'borrado-1@datos-borrados.invalid', 'borrado-1@datos-borrados.invalid')");

        await using (var after = NewFltContext()) await after.Database.MigrateAsync();

        Assert.Equal(["8095550100", ""], await Query("SELECT \"NormalizedPhone\" FROM public.\"Customers\" ORDER BY \"Name\""));
        await Exec("INSERT INTO public.\"Customers\" (\"Id\", \"Name\", \"Phone\", \"Email\", \"NormalizedEmail\", \"NormalizedPhone\") VALUES " +
                   "(gen_random_uuid(), 'Uno', '8295550101', '', '', '8295550101'), (gen_random_uuid(), 'Dos', '8495550102', '', '', '8495550102')");
        await Assert.ThrowsAsync<PostgresException>(() => Exec("INSERT INTO public.\"Customers\" (\"Id\", \"Name\", \"Phone\", \"Email\", \"NormalizedEmail\", \"NormalizedPhone\") VALUES " +
                   "(gen_random_uuid(), 'Repetida', '8095550100', 'ana@correo.com', 'ana@correo.com', '8095550100')"));
    }

    [Fact]
    public async Task REP_08_rolling_back_the_customer_migration_works_even_with_several_customers_without_email()
    {
        await using (var db = NewFltContext()) await db.Database.MigrateAsync();
        await Exec("INSERT INTO public.\"Customers\" (\"Id\", \"Name\", \"Phone\", \"Email\", \"NormalizedEmail\", \"NormalizedPhone\") VALUES " +
                   "(gen_random_uuid(), 'Uno', '8295550101', '', '', '8295550101'), (gen_random_uuid(), 'Dos', '8495550102', '', '', '8495550102')");

        await using (var db = NewFltContext())
            await db.GetService<IMigrator>().MigrateAsync("20261223180658_AddPaymentProofs");

        Assert.Equal(2, (await Query("SELECT \"NormalizedEmail\" FROM public.\"Customers\" WHERE \"NormalizedEmail\" <> ''")).Count);
    }

    [Fact]
    public async Task TIE_08_the_location_migration_keeps_existing_points_with_empty_coordinates()
    {
        await using (var before = NewFltContext())
            await before.GetService<IMigrator>().MigrateAsync("20261224161722_OptionalCustomerEmail");
        await Exec("INSERT INTO public.\"PickupPoints\" (\"Id\", \"Name\", \"Address\", \"HourlyCapacity\", \"IsActive\") VALUES (gen_random_uuid(), 'Punto antiguo', 'Calle Ficticia 9', 2, true)");

        await using (var after = NewFltContext()) await after.Database.MigrateAsync();

        Assert.Equal(["Punto antiguo|null|null"], await Query("SELECT \"Name\" || '|' || COALESCE(\"Latitude\"::text, 'null') || '|' || COALESCE(\"Longitude\"::text, 'null') FROM public.\"PickupPoints\""));
    }

    [Fact]
    public async Task TIE_10_the_brand_migration_moves_the_settings_brand_of_electronics_to_text_and_leaves_intercom_alone()
    {
        await using (var before = NewFltContext())
            await before.GetService<IMigrator>().MigrateAsync("20261224172134_AddPickupPointLocation");
        await Exec("INSERT INTO public.\"Brands\" (\"Id\", \"Name\", \"NormalizedName\", \"IsActive\") VALUES ('11111111-1111-1111-1111-111111111111', 'Kocom', 'kocom', true)");
        const string columns = "\"Id\", \"Area\", \"Name\", \"Category\", \"BrandId\", \"Price\", \"Stock\", \"InstallMinutes\", \"IsActive\", \"PropertyTypes\", \"Usage\", \"CreatedAtUtc\"";
        await Exec($"INSERT INTO public.\"Products\" ({columns}) VALUES " +
                   "(gen_random_uuid(), 'Electronics', 'Telefono ficticio', 'Mobile', '11111111-1111-1111-1111-111111111111', 100, 1, 0, true, '', 'New', now()), " +
                   "(gen_random_uuid(), 'Electronics', 'Consola ficticia', 'Console', NULL, 100, 1, 0, true, '', 'New', now()), " +
                   "(gen_random_uuid(), 'Intercom', 'Videoportero ficticio', 'VideoIntercom', '11111111-1111-1111-1111-111111111111', 100, 1, 60, true, '', NULL, now())");

        await using (var after = NewFltContext()) await after.Database.MigrateAsync();

        Assert.Equal(["Consola ficticia|null|null", "Telefono ficticio|Kocom|null", "Videoportero ficticio|null|11111111-1111-1111-1111-111111111111"],
            await Query("SELECT \"Name\" || '|' || COALESCE(\"BrandName\", 'null') || '|' || COALESCE(\"BrandId\"::text, 'null') FROM public.\"Products\" ORDER BY \"Name\""));
    }

    [Fact]
    public async Task BOT_10_the_api_key_migration_creates_the_table_with_a_unique_hash_and_rolls_back()
    {
        await using var db = NewFltContext();
        await db.Database.MigrateAsync();
        var hash = new string('a', 64);
        await Exec($"INSERT INTO public.\"ApiKeys\" (\"Id\", \"Name\", \"Prefix\", \"KeyHash\", \"Scope\", \"IsActive\", \"CreatedAtUtc\", \"CreatedByUserId\") VALUES ('{Guid.NewGuid()}', 'n8n', 'flt_bot_abcd', '{hash}', 'Chatbot', true, now(), '{Guid.NewGuid()}')");

        // Dos claves con la misma huella no caben: la base lo garantiza, no solo el servicio.
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => Exec($"INSERT INTO public.\"ApiKeys\" (\"Id\", \"Name\", \"Prefix\", \"KeyHash\", \"Scope\", \"IsActive\", \"CreatedAtUtc\", \"CreatedByUserId\") VALUES ('{Guid.NewGuid()}', 'otra', 'flt_bot_abcd', '{hash}', 'Chatbot', true, now(), '{Guid.NewGuid()}')"));
        Assert.Equal("23505", duplicate.SqlState);

        await db.GetService<IMigrator>().MigrateAsync("20261224192411_ElectronicsBrandName"); // la anterior
        Assert.Empty(await Query("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'ApiKeys'"));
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
        Assert.Equal(["ApiKeys", "Appointments", "AuditEntries", "AvailabilityBlocks", "BankAccounts", "Brands", "BusinessProfiles", "Customers", "Files", "InvoiceLines", "Invoices", "OrderDrafts", "OrderLines", "OrderNotes", "OrderNotices", "Orders", "OutgoingEmails", "PaymentProofs", "Payments", "PickupBookings", "PickupPoints", "Products", "RepairRequests", "ServiceRates", "SlotHolds", "Warranties", "__EFMigrationsHistory"],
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
