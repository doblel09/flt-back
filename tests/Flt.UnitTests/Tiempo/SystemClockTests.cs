using Flt.Infrastructure.Tiempo;

namespace Flt.UnitTests.Tiempo;

public class SystemClockTests
{
    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    [Fact]
    public void UtcNow_devuelve_la_hora_en_utc()
    {
        var clock = new SystemClock(new RelojFijo(new DateTimeOffset(2026, 3, 10, 15, 0, 0, TimeSpan.Zero)));

        Assert.Equal(TimeSpan.Zero, clock.UtcNow.Offset);
        Assert.Equal(15, clock.UtcNow.Hour);
    }

    [Fact]
    public void AhoraSantoDomingo_resta_cuatro_horas_a_utc()
    {
        var clock = new SystemClock(new RelojFijo(new DateTimeOffset(2026, 3, 10, 15, 0, 0, TimeSpan.Zero)));

        Assert.Equal(TimeSpan.FromHours(-4), clock.AhoraSantoDomingo.Offset);
        Assert.Equal(11, clock.AhoraSantoDomingo.Hour);
        Assert.Equal(clock.UtcNow, clock.AhoraSantoDomingo);
    }

    [Fact]
    public void AhoraSantoDomingo_cruza_la_medianoche_al_dia_anterior()
    {
        var clock = new SystemClock(new RelojFijo(new DateTimeOffset(2026, 7, 1, 2, 30, 0, TimeSpan.Zero)));

        Assert.Equal(new DateOnly(2026, 6, 30), DateOnly.FromDateTime(clock.AhoraSantoDomingo.DateTime));
        Assert.Equal(22, clock.AhoraSantoDomingo.Hour);
    }

    [Fact]
    public void No_hay_horario_de_verano_en_julio_ni_en_enero()
    {
        foreach (var mes in new[] { 1, 7 })
        {
            var clock = new SystemClock(new RelojFijo(new DateTimeOffset(2026, mes, 15, 12, 0, 0, TimeSpan.Zero)));
            Assert.Equal(TimeSpan.FromHours(-4), clock.AhoraSantoDomingo.Offset);
        }
    }
}
