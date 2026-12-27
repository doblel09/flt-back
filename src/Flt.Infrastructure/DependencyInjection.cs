using Flt.Application.Agenda;
using Flt.Infrastructure.Agenda;
using Flt.Infrastructure.Files;
using Flt.Application.Visits;
using Flt.Infrastructure.Visits;
using Flt.Application.Availability;
using Flt.Infrastructure.Availability;
using Flt.Application.Settings;
using Flt.Infrastructure.Settings;
using Flt.Application.Audit;
using Flt.Application.RateLimiting;
using Flt.Infrastructure.Audit;
using Flt.Infrastructure.RateLimiting;
using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Health;
using Flt.Application.Passwords;
using Flt.Infrastructure.Auth;
using Flt.Emails;
using Flt.Infrastructure.Clock;
using Flt.Infrastructure.Emails;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Passwords;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFltInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Flt")
            ?? throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:Flt.");

        services.AddDbContext<FltDbContext>(o => o.UseNpgsql(connectionString, FltDbContext.ConfigureNpgsql));
        services.AddDbContext<FltIdentityDbContext>(o => o.UseNpgsql(connectionString, FltIdentityDbContext.ConfigureNpgsql));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<IDatabaseProbe, DatabaseProbe>();

        // AddIdentityCore: sin páginas ni rutas de registro (USR-05).
        services.AddIdentityCore<User>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = PasswordPolicy.MinLength;
                o.Tokens.PasswordResetTokenProvider = FltPasswordResetTokenProvider.Name;
                o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = o.Password.RequireNonAlphanumeric = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<FltIdentityDbContext>()
            .AddTokenProvider<FltPasswordResetTokenProvider>(FltPasswordResetTokenProvider.Name);

        services.AddSingleton<IValidateOptions<InitialUsersOptions>, InitialUsersOptionsValidator>();
        services.AddOptions<InitialUsersOptions>()
            .Bind(configuration.GetSection(InitialUsersOptions.SectionName))
            .ValidateOnStart();
        services.AddScoped<InitialUsersSeeder>();

        // Inicio de sesión (003). La clave de firma sale del entorno; la API no arranca si falta o es floja.
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<AuthOptions>>().Value);
        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<UserAuthenticator>();
        services.AddScoped<IUserAuthenticator>(sp => sp.GetRequiredService<UserAuthenticator>());
        services.AddScoped<ISessionStore, SessionStore>();
        services.AddScoped<ISessionValidator, SessionValidator>();
        services.AddScoped<SessionCleaner>();

        // Límites de uso (006): salen de la configuración y se validan al arrancar.
        services.AddSingleton<IValidateOptions<RateLimitOptions>, RateLimitOptionsValidator>();
        services.AddOptions<RateLimitOptions>()
            .Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<RateLimitOptions>>().Value);

        // Historial de cambios (006).
        services.AddScoped<IAuditStore, AuditStore>();

        // Clave del chatbot (027).
        services.AddScoped<Flt.Application.Chatbot.IApiKeyStore, Flt.Infrastructure.Chatbot.ApiKeyStore>();

        // Ajustes del negocio (007).
        services.AddScoped<ISettingsStore, SettingsStore>();

        // Distancias (009): Google Routes en producción; línea recta solo en desarrollo y E2E. La clave sale del entorno.
        services.AddSingleton<IValidateOptions<TravelOptions>, TravelOptionsValidator>();
        services.AddOptions<TravelOptions>()
            .Bind(configuration.GetSection(TravelOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IRouteQuota, InMemoryRouteQuota>(); // TAR-09: el contador va en memoria por ahora
        services.AddSingleton<IRouteCache, InMemoryRouteCache>(); // TAR-08
        if (string.Equals(configuration[$"{TravelOptions.SectionName}:Provider"], "StraightLine", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<ITravelTimeProvider, StraightLineTravelTimeProvider>();
        else
            services.AddSingleton<ITravelTimeProvider>(sp => new GoogleRoutesTravelTimeProvider(new HttpClient(), sp.GetRequiredService<IOptions<TravelOptions>>())); // un solo HttpClient: sin paquetes extra

        // Órdenes de reparación (012).
        services.AddScoped<Flt.Application.Orders.IOrderStore, Flt.Infrastructure.Orders.OrderStore>();
        services.AddScoped<Flt.Application.Orders.IPaymentProofStore, Flt.Infrastructure.Orders.PaymentProofStore>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Orders.ProofReceivedModelProvider>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Orders.OrderReceivedModelProvider>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Orders.AppointmentUpdatedModelProvider>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Orders.NewOrderModelProvider>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Orders.StoreOrderReleasedModelProvider>();

        // Facturas y garantías (015).
        services.AddScoped<Flt.Application.Invoices.IInvoiceStore, Flt.Infrastructure.Invoices.InvoiceStore>();
        services.AddScoped<Flt.Application.Invoices.IWarrantyStore, Flt.Infrastructure.Invoices.WarrantyStore>();
        services.AddSingleton<Flt.Application.Invoices.IInvoicePdfGenerator, Flt.Infrastructure.Invoices.InvoicePdfGenerator>();
        services.AddScoped<IEmailModelProvider, Flt.Infrastructure.Invoices.InvoiceIssuedModelProvider>();

        // Catálogo (019).
        services.AddScoped<Flt.Application.Catalog.IProductStore, Flt.Infrastructure.Catalog.ProductStore>();

        // Borradores de orden del chatbot (028.5).
        services.AddScoped<Flt.Application.Drafts.IOrderDraftStore, Flt.Infrastructure.Drafts.OrderDraftStore>();
        services.AddSingleton(configuration.GetSection(Flt.Application.Drafts.DraftOptions.SectionName).Get<Flt.Application.Drafts.DraftOptions>() ?? new Flt.Application.Drafts.DraftOptions());

        // Aviso de orden completada a n8n (028.6). La dirección y el secreto salen del entorno; sin dirección no se envía nada.
        services.AddSingleton<IValidateOptions<Flt.Application.Notices.NoticeOptions>, Flt.Infrastructure.Notices.NoticeOptionsValidator>();
        services.AddOptions<Flt.Application.Notices.NoticeOptions>()
            .Bind(configuration.GetSection(Flt.Application.Notices.NoticeOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<Flt.Application.Notices.NoticeOptions>>().Value);
        services.AddScoped<Flt.Application.Notices.IOrderNoticeStore, Flt.Infrastructure.Notices.OrderNoticeStore>();
        services.AddSingleton<Flt.Application.Notices.IWebhookSender>(sp =>
        {
            var notices = sp.GetRequiredService<Flt.Application.Notices.NoticeOptions>();
            return new Flt.Infrastructure.Notices.HttpWebhookSender(Flt.Infrastructure.Notices.HttpWebhookSender.CreateClient(notices), notices);
        });

        // Archivos (011).
        services.AddFltFiles(configuration);

        // Disponibilidad (008).
        services.AddScoped<IAvailabilityStore, AvailabilityStore>();
        services.AddScoped<IAgendaStore, AgendaStore>();

        // Puntos de recogida (024).
        services.AddScoped<Flt.Application.Pickup.IPickupStore, Flt.Infrastructure.Pickup.PickupStore>();

        // Cambio de contraseña por enlace (005). La dirección de la web sale del entorno.
        services.AddSingleton<IValidateOptions<WebOptions>, WebOptionsValidator>();
        services.AddOptions<WebOptions>()
            .Bind(configuration.GetSection(WebOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<WebOptions>>().Value);
        services.AddScoped<IPasswordAccounts, PasswordAccounts>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IEmailModelProvider, CreatePasswordModelProvider>();
        services.AddScoped<IEmailModelProvider, PasswordChangedModelProvider>();

        // Correos (004): plantillas en Blazor, cola en la base y envío por SMTP. Los datos del proveedor salen del entorno.
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value);
        services.AddScoped<IOutgoingEmailStore, OutgoingEmailStore>();
        services.AddSingleton<IEmailRenderer, BlazorEmailRenderer>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        return services;
    }
}
