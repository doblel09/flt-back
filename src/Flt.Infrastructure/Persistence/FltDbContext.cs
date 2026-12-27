using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Catalog;
using Flt.Domain.Files;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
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
    public DbSet<Flt.Domain.Chatbot.ApiKey> ApiKeys => Set<Flt.Domain.Chatbot.ApiKey>();
    public DbSet<Flt.Domain.Drafts.OrderDraft> OrderDrafts => Set<Flt.Domain.Drafts.OrderDraft>();
    public DbSet<Flt.Domain.Notices.OrderNotice> OrderNotices => Set<Flt.Domain.Notices.OrderNotice>();
    public DbSet<ServiceRates> ServiceRates => Set<ServiceRates>();
    public DbSet<BusinessProfile> BusinessProfiles => Set<BusinessProfile>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<AvailabilityBlock> AvailabilityBlocks => Set<AvailabilityBlock>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<SlotHold> SlotHolds => Set<SlotHold>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<RepairRequest> RepairRequests => Set<RepairRequest>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderNote> OrderNotes => Set<OrderNote>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentProof> PaymentProofs => Set<PaymentProof>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Warranty> Warranties => Set<Warranty>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<PickupPoint> PickupPoints => Set<PickupPoint>();
    public DbSet<PickupBooking> PickupBookings => Set<PickupBooking>();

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

        modelBuilder.Entity<Flt.Domain.Chatbot.ApiKey>(e =>
        {
            e.ToTable("ApiKeys");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(Flt.Domain.Chatbot.ApiKey.MaxNameLength).IsRequired();
            e.Property(x => x.Prefix).HasMaxLength(Flt.Domain.Chatbot.ApiKey.PrefixLength).IsRequired();
            e.Property(x => x.KeyHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasConversion(UtcDate.ToDb, UtcDate.FromDb);
            e.Property(x => x.RevokedAtUtc).HasConversion(UtcDate.ToNullableDb, UtcDate.FromNullableDb);
            e.Property(x => x.LastUsedAtUtc).HasConversion(UtcDate.ToNullableDb, UtcDate.FromNullableDb);
            // Sin llave foránea: el usuario vive en otro schema y otro contexto (Identity).
            // Una búsqueda por huella en cada petición del chatbot; única por si dos claves nacieran iguales.
            e.HasIndex(x => x.KeyHash).IsUnique();
        });

        modelBuilder.Entity<Flt.Domain.Drafts.OrderDraft>(e =>
        {
            e.ToTable("OrderDrafts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.ContentJson).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(Flt.Domain.Drafts.OrderDraft.MaxIdempotencyKeyLength).IsRequired();
            e.Property(x => x.ConversationId).HasMaxLength(100).IsRequired();
            // Sin llave foránea a la clave ni a la orden: la clave puede anularse y la orden sobrevive al borrador.
            // Abrir el enlace busca por la huella; el código de creación es único por clave del chatbot (BOR-03).
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.ApiKeyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.ApiKeyId, x.ConversationId, x.Status });
            // La tarea de fondo busca los vencidos y los que ya toca borrar.
            e.HasIndex(x => x.ExpiresAtUtc);
        });

        modelBuilder.Entity<Flt.Domain.Notices.OrderNotice>(e =>
        {
            e.ToTable("OrderNotices");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(Flt.Domain.Notices.OrderNotice.MaxErrorLength);
            e.Property(x => x.PayloadJson).IsRequired();
            // Un aviso por orden (AVI-01). Sin llaves foráneas: la orden y el borrador siguen su propia vida (el borrador se borra a los 5 días).
            e.HasIndex(x => x.OrderId).IsUnique();
            // La tarea de fondo busca los pendientes que ya toca enviar.
            e.HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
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
            e.Property(x => x.RejectionReason).HasMaxLength(Appointment.MaxReasonLength);
        });

        // El consecutivo de las órdenes: en PostgreSQL es una secuencia (nunca repite un número).
        if (Database.IsNpgsql()) modelBuilder.HasSequence<int>("OrderNumberSeq");

        modelBuilder.Entity<Customer>(e =>
        {
            e.ToTable("Customers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(RepairRequestRules.MaxNameLength).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(10).IsRequired();
            e.Property(x => x.Email).HasMaxLength(RepairRequestRules.MaxEmailLength).IsRequired();
            e.Property(x => x.NormalizedEmail).HasMaxLength(RepairRequestRules.MaxEmailLength).IsRequired();
            e.Property(x => x.NormalizedPhone).HasMaxLength(10).IsRequired();
            e.Ignore(x => x.HasEmail);
            // REP-08: el correo es opcional. Único solo entre los clientes que lo tienen; el teléfono se busca con un índice que puede repetirse.
            e.HasIndex(x => x.NormalizedEmail).IsUnique().HasFilter("\"NormalizedEmail\" <> ''");
            e.HasIndex(x => x.NormalizedPhone);
        });

        modelBuilder.Entity<Order>(e =>
        {
            e.ToTable("Orders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Channel).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Address).HasMaxLength(RepairRequestRules.MaxAddressLength).IsRequired();
            e.Property(x => x.City).HasMaxLength(RepairRequestRules.MaxCityLength).IsRequired();
            e.Property(x => x.Reference).HasMaxLength(RepairRequestRules.MaxReferenceLength);
            e.Property(x => x.DistanceKm).HasPrecision(8, 1);
            e.Property(x => x.BaseFee).HasPrecision(12, 2);
            e.Property(x => x.DistanceFee).HasPrecision(12, 2);
            e.Property(x => x.Total).HasPrecision(12, 2);
            // 022: el pago inicial cuida que dos a la vez no pasen (el segundo UPDATE ya no encuentra la columna vacía).
            e.Property(x => x.InitialPaymentAmount).HasPrecision(12, 2).IsConcurrencyToken();
            e.Ignore(x => x.HasInitialPayment);
            e.Property(x => x.TermsVersion).HasMaxLength(16).IsRequired();
            e.Property(x => x.TrackingCode).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.TrackingCode).IsUnique();
            // 028.5: un borrador del chatbot da una sola orden (los nulos no cuentan). Sin llave foránea: el borrador se borra a los 5 días de vencer.
            e.HasIndex(x => x.DraftId).IsUnique();
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.ClosedAtUtc);
            e.Ignore(x => x.IsOpen);
            e.Ignore(x => x.IsDataErased);
            e.Ignore(x => x.IsEquipment);
            e.Ignore(x => x.IsStore);
            e.Ignore(x => x.ReleaseAtUtc);
            // 025: el punto donde se recoge una orden de tienda. El punto solo se desactiva, nunca se borra.
            e.HasOne<PickupPoint>().WithMany().HasForeignKey(x => x.PickupPointId).OnDelete(DeleteBehavior.Restrict);
            // La tarea que libera lo que no se recoge busca las pendientes de tienda por su hora de recogida.
            e.HasIndex(x => new { x.Type, x.Status, x.PickupAtUtc });
        });

        modelBuilder.Entity<OrderLine>(e =>
        {
            e.ToTable("OrderLines");
            e.HasKey(x => x.Id);
            e.Property(x => x.ProductName).HasMaxLength(Flt.Domain.Catalog.Product.MaxNameLength).IsRequired();
            e.Property(x => x.UnitPrice).HasPrecision(12, 2);
            e.Ignore(x => x.Subtotal);
            e.HasIndex(x => x.OrderId);
            // Las líneas no se borran con el producto: el producto solo se desactiva (019).
            e.HasOne<Flt.Domain.Catalog.Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RepairRequest>(e =>
        {
            e.ToTable("RepairRequests");
            e.HasKey(x => x.Id);
            e.Property(x => x.BrandName).HasMaxLength(Flt.Domain.Settings.Brand.MaxNameLength).IsRequired();
            e.Property(x => x.Model).HasMaxLength(RepairRequestRules.MaxModelLength);
            e.Property(x => x.Symptoms).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(RepairRequestRules.MaxDescriptionLength);
            e.Property(x => x.PropertyType).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Ignore(x => x.SymptomList);
            e.HasIndex(x => x.OrderId).IsUnique();
        });

        modelBuilder.Entity<OrderNote>(e =>
        {
            e.ToTable("OrderNotes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Text).HasMaxLength(OrderNote.MaxLength).IsRequired();
            e.Property(x => x.AuthorName).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.OrderId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<Payment>(e =>
        {
            e.ToTable("Payments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.OrderId);
            e.HasIndex(x => x.InvoiceId);
            // 026: un comprobante aprobado genera un solo pago, aunque dos aprobaciones lleguen a la vez.
            e.HasIndex(x => x.ProofId).IsUnique().HasFilter("\"ProofId\" IS NOT NULL");
        });

        modelBuilder.Entity<PaymentProof>(e =>
        {
            e.ToTable("PaymentProofs");
            e.HasKey(x => x.Id);
            // El estado cuida que dos verificaciones a la vez no pasen: la segunda ya no encuentra «por verificar».
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired().IsConcurrencyToken();
            e.Property(x => x.RejectionReason).HasMaxLength(PaymentProof.MaxReasonLength);
            e.HasIndex(x => x.OrderId);
            // Una orden tiene a lo sumo un comprobante por verificar y uno aprobado, aunque dos subidas coincidan.
            e.HasIndex(x => x.OrderId, "IX_PaymentProofs_OrderId_Pending").IsUnique().HasFilter("\"Status\" = 'PendingReview'");
            e.HasIndex(x => x.OrderId, "IX_PaymentProofs_OrderId_Approved").IsUnique().HasFilter("\"Status\" = 'Approved'");
            // El archivo no lleva llave foránea: la fila y el archivo se borran juntos con los datos del cliente (016).
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        // El consecutivo de las facturas: en PostgreSQL es una secuencia (nunca repite un número). Se asigna solo al emitir (FAC-05).
        if (Database.IsNpgsql()) modelBuilder.HasSequence<int>("InvoiceNumberSeq");

        modelBuilder.Entity<Invoice>(e =>
        {
            e.ToTable("Invoices");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            // El estado y lo cobrado cuidan que dos personas a la vez no emitan dos veces ni pasen del saldo.
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired().IsConcurrencyToken();
            e.Property(x => x.PaidAmount).HasPrecision(12, 2).IsConcurrencyToken();
            e.Property(x => x.CustomerName).HasMaxLength(RepairRequestRules.MaxNameLength);
            e.Property(x => x.CustomerEmail).HasMaxLength(RepairRequestRules.MaxEmailLength);
            e.Property(x => x.CustomerPhone).HasMaxLength(10);
            e.Property(x => x.Subtotal).HasPrecision(12, 2);
            e.Property(x => x.TravelFee).HasPrecision(12, 2);
            e.Property(x => x.Discount).HasPrecision(12, 2);
            e.Property(x => x.EvaluationDiscount).HasPrecision(12, 2);
            e.Property(x => x.Total).HasPrecision(12, 2);
            e.Property(x => x.WarrantyTitle).HasMaxLength(80);
            e.Property(x => x.WarrantyText).HasMaxLength(2600);
            e.Property(x => x.BusinessName).HasMaxLength(Flt.Domain.Settings.BusinessProfile.MaxNameLength);
            e.Property(x => x.BusinessEmail).HasMaxLength(Flt.Domain.Settings.BusinessProfile.MaxEmailLength);
            e.Property(x => x.BusinessPhone).HasMaxLength(Flt.Domain.Settings.BusinessProfile.MaxPhoneLength);
            e.Property(x => x.BusinessAddress).HasMaxLength(Flt.Domain.Settings.BusinessProfile.MaxAddressLength);
            e.Property(x => x.VoidReason).HasMaxLength(Invoice.MaxReasonLength);
            e.Ignore(x => x.Balance);
            // Sin llaves foráneas a la orden ni al cliente: se borran a los 60 días y las facturas se conservan (016).
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.OrderId);
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<InvoiceLine>(e =>
        {
            e.ToTable("InvoiceLines");
            e.HasKey(x => x.Id);
            e.Property(x => x.Description).HasMaxLength(InvoiceLine.MaxDescriptionLength).IsRequired();
            e.Property(x => x.UnitPrice).HasPrecision(12, 2);
            e.Ignore(x => x.Total);
            // Un producto nunca se borra (se desactiva), así que la línea puede apuntarle sin que estorbe.
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ProductId);
            e.HasIndex(x => new { x.InvoiceId, x.Position });
        });

        modelBuilder.Entity<Warranty>(e =>
        {
            e.ToTable("Warranties");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Coverage).HasMaxLength(Warranty.MaxTextLength);
            e.Property(x => x.Exclusions).HasMaxLength(Warranty.MaxTextLength);
            e.Ignore(x => x.IsConfigured);
            e.Ignore(x => x.Title);
            e.HasIndex(x => x.Type).IsUnique();
        });

        modelBuilder.Entity<Product>(e =>
        {
            e.ToTable("Products");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Name).HasMaxLength(Product.MaxNameLength).IsRequired();
            e.Property(x => x.Model).HasMaxLength(Product.MaxModelLength);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Price).HasPrecision(12, 2);
            e.Property(x => x.Description).HasMaxLength(Product.MaxDescriptionLength);
            e.Property(x => x.Includes).HasMaxLength(Product.MaxIncludesLength);
            e.Property(x => x.PropertyTypesText).HasColumnName("PropertyTypes").HasMaxLength(48).IsRequired();
            e.Property(x => x.Usage).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.Condition).HasMaxLength(Product.MaxConditionLength);
            e.Property(x => x.BrandName).HasMaxLength(Product.MaxBrandNameLength);
            e.Ignore(x => x.PropertyTypes);
            e.Ignore(x => x.IsAvailable);
            e.Ignore(x => x.IsPublicIntercom);
            e.Ignore(x => x.IsPublicElectronics);
            // Quitar una marca la desactiva, nunca la borra; aun así la base no deja borrar una que un producto usa.
            e.HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
            // Lo que se consulta: los productos de un área, activos o no.
            e.HasIndex(x => new { x.Area, x.IsActive });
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
            e.Property(x => x.UploadConversationId).HasMaxLength(100);
            e.Property(x => x.UploadedByVisitor).HasMaxLength(64);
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
            e.Property(x => x.VisitorId).HasMaxLength(64);
            e.HasIndex(x => new { x.Area, x.VisitorId });
            e.Property(x => x.AddressHash).HasMaxLength(64);
            e.HasIndex(x => new { x.Area, x.AddressHash });
        });

        modelBuilder.Entity<AvailabilityBlock>(e =>
        {
            e.ToTable("AvailabilityBlocks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Area).HasConversion<string>().HasMaxLength(16).IsRequired();
            // Un punto nunca se borra (se desactiva); aun así la base no deja borrar uno que tiene horas.
            e.HasOne<PickupPoint>().WithMany().HasForeignKey(x => x.PickupPointId).OnDelete(DeleteBehavior.Restrict);
            // Lo que se consulta: los bloques de un área (y de un punto) en un rango de fechas.
            e.HasIndex(x => new { x.Area, x.PickupPointId, x.Date, x.Start });
        });

        modelBuilder.Entity<PickupPoint>(e =>
        {
            e.ToTable("PickupPoints");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(PickupPoint.MaxNameLength).IsRequired();
            e.Property(x => x.Address).HasMaxLength(PickupPoint.MaxAddressLength).IsRequired();
        });

        modelBuilder.Entity<PickupBooking>(e =>
        {
            e.ToTable("PickupBookings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            // 025: la recogida pertenece a la orden de tienda que la confirmó. Las órdenes no se borran.
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.OrderId);
            e.HasOne<PickupPoint>().WithMany().HasForeignKey(x => x.PickupPointId).OnDelete(DeleteBehavior.Restrict);
            // Lo que se consulta: lo que ocupa cada hora de un punto.
            e.HasIndex(x => new { x.PickupPointId, x.StartUtc });
        });
    }
}
