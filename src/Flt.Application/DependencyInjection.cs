using Flt.Application.Agenda;
using Flt.Application.Visits;
using Flt.Application.Availability;
using Flt.Application.Settings;
using Flt.Application.Audit;
using Flt.Application.Auth;
using Flt.Application.Emails;
using Flt.Application.Health;
using Flt.Application.Passwords;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddFltApplication(this IServiceCollection services)
    {
        services.AddSingleton<HealthCache>(); // 028.9: la caché de 5 s del estado se comparte entre peticiones
        services.AddScoped<HealthService>();
        services.AddScoped<IHealthService, CachedHealthService>();
        services.AddScoped<Files.IFileService, Files.FileService>();
        services.AddScoped<Orders.IRepairService, Orders.RepairService>();
        services.AddScoped<Orders.IEquipmentCart, Orders.EquipmentCart>();
        services.AddScoped<Orders.IEquipmentOrderService, Orders.EquipmentOrderService>();
        services.AddScoped<Orders.IStoreCart, Orders.StoreCart>();
        services.AddScoped<Orders.IStoreOrderService, Orders.StoreOrderService>();
        services.AddScoped<Orders.ITrackingService, Orders.TrackingService>();
        services.AddScoped<Orders.IOrderManagementService, Orders.OrderManagementService>();
        services.AddScoped<Orders.IPrivacyService, Orders.PrivacyService>();
        services.AddScoped<Orders.IPaymentProofService, Orders.PaymentProofService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPasswordService, PasswordService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IEmailQueue, EmailQueue>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<Chatbot.IApiKeyService, Chatbot.ApiKeyService>();
        services.AddScoped<Chatbot.IBotLookupService, Chatbot.BotLookupService>();
        services.AddScoped<Drafts.IOrderDraftService, Drafts.OrderDraftService>();
        services.AddScoped<Notices.IOrderNoticeService, Notices.OrderNoticeService>();
        services.AddScoped<Invoices.IInvoiceService, Invoices.InvoiceService>();
        services.AddScoped<Invoices.IWarrantyService, Invoices.WarrantyService>();
        services.AddScoped<Invoices.IInvoiceDocumentBuilder, Invoices.InvoiceDocumentBuilder>();
        services.AddScoped<Catalog.ICatalogService, Catalog.CatalogService>();
        services.AddScoped<Catalog.IProductService, Catalog.ProductService>();
        services.AddScoped<IRatesService, RatesService>();
        services.AddScoped<IBrandService, BrandService>();
        services.AddScoped<IBusinessService, BusinessService>();
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<Pickup.IPickupService, Pickup.PickupService>();
        services.AddScoped<IVisitRouteResolver, VisitRouteResolver>();
        services.AddScoped<IVisitQuoteService, VisitQuoteService>();
        services.AddScoped<IAgendaService, AgendaService>();
        services.AddScoped<IFailedEmailsService, FailedEmailsService>();
        services.AddScoped<EmailDispatcher>();
        return services;
    }
}
