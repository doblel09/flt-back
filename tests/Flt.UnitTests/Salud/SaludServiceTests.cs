using Flt.Application.Comun;
using Flt.Application.Salud;

namespace Flt.UnitTests.Salud;

public class SaludServiceTests
{
    private sealed class SondaFalsa(bool disponible) : IBaseDatosSonda
    {
        public Task<bool> EstaDisponibleAsync(CancellationToken cancellationToken) => Task.FromResult(disponible);
    }

    private sealed class RelojFalso : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
        public DateTimeOffset AhoraSantoDomingo => UtcNow.ToOffset(TimeSpan.FromHours(-4));
    }

    [Fact]
    public async Task Con_la_base_disponible_es_saludable_y_trae_la_hora_de_santo_domingo()
    {
        var service = new SaludService(new SondaFalsa(true), new RelojFalso());

        var resultado = await service.ObtenerAsync(CancellationToken.None);

        Assert.True(resultado.EsSaludable);
        Assert.Equal("ok", resultado.Salud!.Estado);
        Assert.Equal(TimeSpan.FromHours(-4), resultado.Salud.HoraSantoDomingo.Offset);
    }

    [Fact]
    public async Task Con_la_base_apagada_no_es_saludable()
    {
        var service = new SaludService(new SondaFalsa(false), new RelojFalso());

        var resultado = await service.ObtenerAsync(CancellationToken.None);

        Assert.False(resultado.EsSaludable);
        Assert.Null(resultado.Salud);
    }
}
