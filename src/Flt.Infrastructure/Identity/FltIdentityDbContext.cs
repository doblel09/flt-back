using Flt.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Usuarios, roles y credenciales. Vive en el schema `identity`, separado de los modelos del negocio.
/// </summary>
public sealed class FltIdentityDbContext(DbContextOptions<FltIdentityDbContext> options)
    : IdentityDbContext<User, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "identity";

    public DbSet<Session> Sessions => Set<Session>();

    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder options)
        => options.MigrationsHistoryTable("__EFMigrationsHistory", Schema);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        // Nombres de tabla simples, todas en el schema `identity`.
        builder.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.Property(u => u.Name).HasMaxLength(200).IsRequired();
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(32).IsRequired();
        });
        builder.Entity<Session>(e =>
        {
            e.ToTable("Sessions");
            e.HasKey(s => s.Id);
            // Fechas como DateTime UTC: PostgreSQL las guarda igual (timestamptz) y SQLite sí puede compararlas.
            e.Property(s => s.CreatedAt).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            e.Property(s => s.RefreshExpiresAt).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            e.Property(s => s.RevokedAt).HasConversion(UtcDate.ToNullableDb, UtcDate.FromNullableDb);
            // El hash vigente es token de concurrencia: dos refresh a la vez con el mismo token no ganan los dos.
            e.Property(s => s.RefreshTokenHash).HasMaxLength(128).IsRequired().IsConcurrencyToken();
            e.Property(s => s.PreviousRefreshTokenHash).HasMaxLength(128);
            e.HasIndex(s => s.RefreshTokenHash).IsUnique();
            e.HasIndex(s => s.PreviousRefreshTokenHash);
            e.HasIndex(s => s.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("Roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
    }
}

internal static class UtcDate
{
    public static readonly System.Linq.Expressions.Expression<Func<DateTimeOffset, DateTime>> ToDb = v => v.UtcDateTime;
    public static readonly System.Linq.Expressions.Expression<Func<DateTime, DateTimeOffset>> FromDb =
        v => new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public static readonly System.Linq.Expressions.Expression<Func<DateTimeOffset?, DateTime?>> ToNullableDb = v => v == null ? null : v.Value.UtcDateTime;
    public static readonly System.Linq.Expressions.Expression<Func<DateTime?, DateTimeOffset?>> FromNullableDb =
        v => v == null ? null : new DateTimeOffset(DateTime.SpecifyKind(v.Value, DateTimeKind.Utc));
}
