using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Files;
using Flt.Domain.Availability;
using Flt.Domain.Settings;
using Flt.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Flt.Infrastructure.Persistence;

/// <summary>Modelos del negocio. Viven en el schema `public`; Identity tiene el suyo (ver FltIdentityDbContext).</summary>
public sealed class FltDbContext(DbContextOptions<FltDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    public DbSet<OutgoingEmail> OutgoingEmails => Set<OutgoingEmail>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<ServiceRates> ServiceRates => Set<ServiceRates>();
    public DbSet<BusinessProfile> BusinessProfiles => Set<BusinessProfile>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<AvailabilityBlock> AvailabilityBlocks => Set<AvailabilityBlock>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<SlotHold> SlotHolds => Set<SlotHold>();
    public DbSet<StoredFile> Files => Set<StoredFile>();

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

        modelBuilder.Entity<AuditEntry>(e =>
        {
            e.ToTable("AuditEntries");
            e.HasKey(x => x.Id);
            e.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.OldValue).HasMaxLength(AuditEntry.MaxValueLength);
            e.Property(x => x.NewValue).HasMaxLength(AuditEntry.MaxValueLength);
            // Sin llave foránea: el usuario vive en otro schema y otro contexto (Identity).
            e.Property(x => x.CreatedAt).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            // El historial de una entidad, y el de un usuario.
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        modelBuilder.Entity<ServiceRates>(e =>
        {
            e.ToTable("ServiceRates");
            e.HasKey(x => x.Id);
            e.Property(x => x.BaseFee).HasPrecision(12, 2);
            e.Property(x => x.PerKmFee).HasPrecision(12, 2);
            e.Ignore(x => x.HasStartPoint);
        });

        modelBuilder.Entity<BusinessProfile>(e =>
        {
            e.ToTable("BusinessProfiles");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(BusinessProfile.MaxNameLength).IsRequired();
            e.Property(x => x.Email).HasMaxLength(BusinessProfile.MaxEmailLength);
            e.Property(x => x.Phone).HasMaxLength(BusinessProfile.MaxPhoneLength);
            e.Property(x => x.WhatsApp).HasMaxLength(BusinessProfile.MaxPhoneLength);
            e.Property(x => x.InvoiceAddress).HasMaxLength(BusinessProfile.MaxAddressLength);
        });

        modelBuilder.Entity<Brand>(e =>
        {
            e.ToTable("Brands");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(Brand.MaxNameLength).IsRequired();
            e.Property(x => x.NormalizedName).HasMaxLength(Brand.MaxNameLength).IsRequired();
            // «kocom» y «Kocom» son la misma marca: lo garantiza la base, no solo el servicio.
            e.HasIndex(x => x.NormalizedName).IsUnique();
        });

        modelBuilder.Entity<BankAccount>(e =>
        {
            e.ToTable("BankAccounts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Bank).HasMaxLength(BankAccount.MaxBankLength).IsRequired();
            e.Property(x => x.Number).HasMaxLength(BankAccount.MaxNumberLength).IsRequired();
            e.Property(x => x.Holder).HasMaxLength(BankAccount.MaxHolderLength).IsRequired();
        });

        modelBuilder.Entity<Appointment>(e =>
        {
            e.ToTable("Appointments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            // Lo que se consulta: las citas de un área en un rango de horas.
            e.HasIndex(x => new { x.Area, x.StartUtc });
        });

        modelBuilder.Entity<StoredFile>(e =>
        {
            e.ToTable("Files");
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(120).IsRequired();
            e.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(24).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(FileRules.MaxFileNameLength).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(40).IsRequired();
            e.Property(x => x.OwnerKind).HasMaxLength(24);
            e.HasIndex(x => x.Key).IsUnique();
            // Lo que se consulta: los archivos sin dueño, para borrarlos a las 24 horas.
            e.HasIndex(x => new { x.OwnerId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<SlotHold>(e =>
        {
            e.ToTable("SlotHolds");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasConversion<string>().HasMaxLength(16).IsRequired();
            // Un apartado vencido se conserva un rato: confirmarlo después sirve para decir que la hora se ocupó (BOT-07).
            // Por eso el índice no es único: CIT-05 lo garantiza el candado por área.
            e.HasIndex(x => new { x.Area, x.StartUtc });
        });

        modelBuilder.Entity<AvailabilityBlock>(e =>
        {
            e.ToTable("AvailabilityBlocks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasConversion<string>().HasMaxLength(16).IsRequired();
            // Lo que se consulta: los bloques de un área en un rango de fechas.
            e.HasIndex(x => new { x.Area, x.Date, x.Start });
        });
    }
}
