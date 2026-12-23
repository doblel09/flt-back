using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Flt.Infrastructure.Persistence;

/// <summary>Modelos del negocio. Viven en el schema `public`; Identity tiene el suyo (ver FltIdentityDbContext).</summary>
public sealed class FltDbContext(DbContextOptions<FltDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    /// <summary>Cada contexto guarda su historial de migraciones en su propio schema.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder options)
        => options.MigrationsHistoryTable("__EFMigrationsHistory", Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.HasDefaultSchema(Schema);
}
