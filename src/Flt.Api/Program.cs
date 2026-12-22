using Flt.Application;
using Flt.Infrastructure;
using Flt.Infrastructure.Identidad;
using Flt.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
var origenes = builder.Configuration.GetSection("Cors:Origenes").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddFltApplication();
builder.Services.AddFltInfrastructure(builder.Configuration);

var app = builder.Build();

// BAS-02: la base se crea sola. Se activa con Database:MigrarAlIniciar (contenedores); las pruebas lo apagan.
if (app.Configuration.GetValue<bool>("Database:MigrarAlIniciar"))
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
}

app.UseCors();
app.MapControllers();

app.Run();

public partial class Program;
