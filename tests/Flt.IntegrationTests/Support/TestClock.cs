using Flt.Application.Common;

namespace Flt.IntegrationTests.Support;

/// <summary>Reloj de pruebas. Empieza en un límite de intervalo TOTP (múltiplo de 30 segundos).</summary>
public sealed class TestClock : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);

    public DateTimeOffset SantoDomingoNow => UtcNow.ToOffset(TimeSpan.FromHours(-4));

    public void Advance(TimeSpan time) => UtcNow += time;

    public void Set(DateTimeOffset now) => UtcNow = now;
}
