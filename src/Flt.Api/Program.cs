using Flt.Api;
using Flt.Api.Auth;
using Flt.Api.Authorization;
using Flt.Api.Emails;
using Flt.Api.Errors;
using Flt.Api.RateLimiting;
using Flt.Application;
using Flt.Infrastructure;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Flt.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddFltApplication();
builder.Services.AddFltInfrastructure(builder.Configuration);
builder.Services.AddFltAuthentication(builder.Configuration);
builder.Services.AddFltAuthorization();
builder.Services.AddFltErrorHandling();
builder.Services.AddFltRateLimiting();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Flt.Api.Bot.BotOpenApiBuilder>(); // 028.5: /openapi/bot.json, armado una vez con lo que ve el explorador de la API
builder.Services.AddScoped<Flt.Application.Visits.IVisitorContext, Flt.Api.Visits.HttpVisitorContext>();
builder.Services.AddSingleton<Flt.Application.Visits.IVisitorAddressHasher, Flt.Application.Visits.VisitorAddressHasher>(); // 028.95: la dirección solo se guarda como hash con clave
builder.Services.AddScoped<Flt.Application.Audit.ICurrentUser, Flt.Api.Errors.HttpCurrentUser>();

// Envío de correos en segundo plano. Las pruebas lo apagan con Emails:Dispatch:Enabled y llaman al despachador a mano.
if (builder.Configuration.GetValue("Emails:Dispatch:Enabled", true))
    builder.Services.AddHostedService<EmailDispatchService>();

// Fotos sin orden: se borran a las 24 horas. Las pruebas lo apagan con Storage:OrphanCleanupEnabled.
if (builder.Configuration.GetValue("Storage:OrphanCleanupEnabled", true))
    builder.Services.AddHostedService<Flt.Api.Files.OrphanFileCleanupService>();

// Datos de órdenes cerradas hace 60 días (SEG-08): una vez al día. Las pruebas lo apagan con Privacy:ErasureEnabled.
if (builder.Configuration.GetValue("Privacy:ErasureEnabled", true))
    builder.Services.AddHostedService<Flt.Api.Orders.DataErasureService>();

// Lo que no se recoge se libera 48 horas después de la hora de recogida (TIE-07). Las pruebas la apagan con Store:ReleaseEnabled.
if (builder.Configuration.GetValue("Store:ReleaseEnabled", true))
    builder.Services.AddHostedService<Flt.Api.Orders.StoreReleaseService>();

// Borradores del chatbot vencidos: se marcan y, a los 5 días de caducar, se borran con sus fotos (BOR-08). Las pruebas lo apagan con Drafts:CleanupEnabled.
if (builder.Configuration.GetValue("Drafts:CleanupEnabled", true))
    builder.Services.AddHostedService<Flt.Api.Drafts.OrderDraftCleanupService>();

// El aviso de orden completada a n8n (028.6): se envía firmado, con reintentos, aparte de la orden. Las pruebas lo apagan con Notices:SenderEnabled.
if (builder.Configuration.GetValue("Notices:SenderEnabled", true))
    builder.Services.AddHostedService<Flt.Api.Notices.OrderNoticeSenderService>();

var app = builder.Build();

// BAS-02: la base se crea sola. Se activa con Database:MigrateOnStartup (contenedores); las pruebas lo apagan.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    // Orden fijo: primero Identity, luego el negocio.
    foreach (var db in new DbContext[]
             {
                 scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>(),
                 scope.ServiceProvider.GetRequiredService<FltDbContext>(),
             })
    {
        await db.Database.MigrateAsync();

        // EF avisa solo con un mensaje informativo si no encuentra migraciones (por ejemplo, ensamblados
        // desalineados). Mejor no arrancar que servir con una base vacía.
        if (!(await db.Database.GetAppliedMigrationsAsync()).Any())
            throw new InvalidOperationException($"No se aplicó ninguna migración de {db.GetType().Name}. Revisa las versiones de EF Core en Flt.Infrastructure.");
    }

    // 007: las marcas iniciales y los registros únicos de ajustes, una sola vez.
    SettingsSeeder.Seed(scope.ServiceProvider.GetRequiredService<FltDbContext>());

    // USR-05: los usuarios iniciales se crean una sola vez; repetir el proceso no cambia nada.
    await scope.ServiceProvider.GetRequiredService<InitialUsersSeeder>().SeedAsync();
}

// 028.9: avisos de publicación (red del túnel y host permitido) y cabeceras de seguridad en toda respuesta, también las de error.
ProductionAdvisories.Log(app.Logger, app.Environment, app.Services.GetRequiredService<VisitorResolver>(), app.Configuration["AllowedHosts"]);
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseFltErrorHandling();
app.UseCors();
app.UseMiddleware<Flt.Api.Drafts.DraftLinkHeadersMiddleware>(); // 028.5: el enlace de un borrador no se guarda, no se refiere y no se indexa
app.UseAuthentication();
app.UseMiddleware<Flt.Api.Bot.ChatbotKeyMiddleware>(); // 027: en /v1/bot solo vale la clave
app.UseRateLimiter(); // después de saber quién es: el límite general cuenta por cuenta
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
