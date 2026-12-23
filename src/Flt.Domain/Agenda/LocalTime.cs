namespace Flt.Domain.Agenda;

/// <summary>La hora de Santo Domingo (UTC-4, sin horario de verano): lo que se publica y se ve es local; lo que se guarda es UTC.</summary>
public static class LocalTime
{
    public const int OffsetHours = -4;

    /// <summary>El día y el minuto (desde la medianoche) de Santo Domingo para una hora UTC.</summary>
    public static (DateOnly Day, int Minute) FromUtc(DateTime utc)
    {
        var local = utc.AddHours(OffsetHours);
        return (DateOnly.FromDateTime(local), local.Hour * 60 + local.Minute);
    }

    /// <summary>La hora UTC de un minuto (desde la medianoche) de un día de Santo Domingo.</summary>
    public static DateTime ToUtc(DateOnly day, int minute)
        => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue).AddMinutes(minute).AddHours(-OffsetHours), DateTimeKind.Utc);
}
