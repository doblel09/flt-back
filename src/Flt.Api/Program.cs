using Flt.Api.Auth;
using Flt.Api.Authorization;
using Flt.Api.Emails;
using Flt.Application;
using Flt.Infrastructure;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddFltApplication();
builder.Services.AddFltInfrastructure(builder.Configuration);
builder.Services.AddFltAuthentication(builder.Configuration);
builder.Services.AddFltAuthorization();

// Envío de correos en segundo plano. Las pruebas lo apagan con Emails:Dispatch:Enabled y llaman al despachador a mano.
if (builder.Configuration.GetValue("Emails:Dispatch:Enabled", true))
    builder.Services.AddHostedService<EmailDispatchService>();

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

    // USR-05: los usuarios iniciales se crean una sola vez; repetir el proceso no cambia nada.
    await scope.ServiceProvider.GetRequiredService<InitialUsersSeeder>().SeedAsync();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
