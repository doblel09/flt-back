using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Usuarios, roles y credenciales. Vive en el schema `identity`, separado de los modelos del negocio.
/// Nace vacío: el requerimiento 002 agrega ASP.NET Core Identity.
/// </summary>
public sealed class FltIdentityDbContext(DbContextOptions<FltIdentityDbContext> options) : DbContext(options)
{
    public const string Schema = "identity";

    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder options)
        => options.MigrationsHistoryTable("__EFMigrationsHistory", Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.HasDefaultSchema(Schema);
}
