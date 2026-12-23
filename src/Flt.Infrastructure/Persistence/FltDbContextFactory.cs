using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Flt.Infrastructure.Persistence;

/// <summary>Solo para `dotnet ef`. No se usa al ejecutar la API.</summary>
public sealed class FltDbContextFactory : IDesignTimeDbContextFactory<FltDbContext>
{
    public FltDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FltDbContext>()
            .UseNpgsql("Host=localhost;Database=flt;Username=flt;Password=design-time-only", FltDbContext.ConfigureNpgsql)
            .Options;
        return new FltDbContext(options);
    }
}
