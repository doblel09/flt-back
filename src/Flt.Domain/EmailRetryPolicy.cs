namespace Flt.Domain;

/// <summary>Cuántos intentos tiene un correo y cuánto se espera entre uno y otro.</summary>
/// <param name="MaxAttempts">Intentos en total: el primero más los reintentos.</param>
/// <param name="Delays">Espera tras el primer, segundo… intento fallido. Si faltan, se repite la última.</param>
public sealed record EmailRetryPolicy(int MaxAttempts, IReadOnlyList<TimeSpan> Delays)
{
    /// <summary>Espera antes del siguiente intento, o null si ya se agotaron.</summary>
    public TimeSpan? DelayAfter(int failedAttempts)
    {
        if (failedAttempts >= MaxAttempts) return null;
        if (Delays.Count == 0) return TimeSpan.Zero;
        return Delays[Math.Min(Math.Max(failedAttempts, 1) - 1, Delays.Count - 1)];
    }
}
