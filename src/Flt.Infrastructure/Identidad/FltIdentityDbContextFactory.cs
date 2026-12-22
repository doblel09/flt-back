using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Flt.Infrastructure.Identidad;

/// <summary>Solo para `dotnet ef`. No se usa al ejecutar la API.</summary>
public sealed class FltIdentityDbContextFactory : IDesignTimeDbContextFactory<FltIdentityDbContext>
{
    public FltIdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FltIdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=flt;Username=flt;Password=solo-diseno", FltIdentityDbContext.ConfigurarNpgsql)
            .Options;
        return new FltIdentityDbContext(options);
    }
}
