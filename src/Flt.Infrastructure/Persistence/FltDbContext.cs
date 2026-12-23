using Flt.Domain;
using Flt.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Flt.Infrastructure.Persistence;

/// <summary>Modelos del negocio. Viven en el schema `public`; Identity tiene el suyo (ver FltIdentityDbContext).</summary>
public sealed class FltDbContext(DbContextOptions<FltDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    public DbSet<OutgoingEmail> OutgoingEmails => Set<OutgoingEmail>();

    /// <summary>Cada contexto guarda su historial de migraciones en su propio schema.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder options)
        => options.MigrationsHistoryTable("__EFMigrationsHistory", Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<OutgoingEmail>(e =>
        {
            e.ToTable("OutgoingEmails");
            e.HasKey(x => x.Id);
            e.Property(x => x.Template).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.Recipient).HasMaxLength(320).IsRequired();
            e.Property(x => x.ReferenceType).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.FailureReason).HasConversion<string>().HasMaxLength(32);
            // Mismo manejo de fechas que Session: DateTime UTC, porque SQLite no compara DateTimeOffset.
            e.Property(x => x.CreatedAt).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            e.Property(x => x.NextAttemptAt).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            e.Property(x => x.LastAttemptAt).HasConversion(UtcDate.ToNullableDb, UtcDate.FromNullableDb);
            e.Property(x => x.SentAt).HasConversion(UtcDate.ToNullableDb, UtcDate.FromNullableDb);
            // Lo que busca el despachador (pendientes ya vencidos) y la página de fallidos.
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.Status, x.LastAttemptAt });
        });
    }
}
