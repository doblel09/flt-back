namespace Flt.Emails.Templates;

/// <summary>Textos que comparten el HTML y la versión de solo texto, para que nunca se desalineen.</summary>
public static class EmailContent
{
    public const string BrandName = "FLT Technologies";
    public const string FooterLine1 = "FLT Technologies, Santo Domingo Este";
    public const string FooterLine2 = "829-780-8056";

    public const string CreatePasswordSubject = "Crea tu contraseña";
    public const string CreatePasswordPreheader = "Usa este enlace para crear tu contraseña.";
    public const string CreatePasswordIntro = "Recibimos una solicitud para cambiar la contraseña de tu cuenta en el panel.";
    public const string CreatePasswordButton = "Crear contraseña";
    public const string CreatePasswordIgnore = "Si no lo pediste, ignora este correo. Tu contraseña no cambiará.";
    public const string LinkFallbackIntro = "Si el botón no abre, copia este enlace:";

    public const string PasswordChangedSubject = "Tu contraseña cambió";
    public const string PasswordChangedPreheader = "La contraseña de tu cuenta en el panel cambió.";
    public const string PasswordChangedSessions = "Cerramos tu sesión en todos los equipos. Entra otra vez con la contraseña nueva.";
    public const string PasswordChangedWasNotYouQuestion = "¿No fuiste tú?";
    public const string PasswordChangedWasNotYouAnswer = " Pide un enlace nuevo en la página de acceso, con “Olvidé mi contraseña”, y avisa al administrador.";

    public const string OrderReceivedSubject = "Recibimos tu solicitud";
    public const string OrderReceivedPreheader = "Tu solicitud de reparación llegó.";
    public const string OrderReceivedButton = "Ver mi orden";

    public const string OrderReceivedStoreSubject = "Recibimos tu orden";
    public const string OrderReceivedStorePreheader = "Tu orden de electrónicos llegó.";

    public static string OrderReceivedSubjectOf(bool isStore) => isStore ? OrderReceivedStoreSubject : OrderReceivedSubject;

    public static string OrderReceivedPreheaderOf(bool isStore) => isStore ? OrderReceivedStorePreheader : OrderReceivedPreheader;

    public const string OrderReceivedStoreIntro = "Apartamos tus productos. Pasa por ellos en el punto y la hora que elegiste.";

    public static string OrderReceivedStoreCancelNote(bool isTransfer)
        => (isTransfer ? "Haz la transferencia a las cuentas que ves en tu orden. " : "") + "Puedes cancelar desde ese enlace hasta 6 horas antes de la hora de recogida. Si no la recoges, la liberamos 48 horas después.";

    public static string OrderReceivedIntro(bool hasAppointment)
        => hasAppointment ? "Tu cita está pendiente. Te escribiremos cuando la aprobemos."
            : "Tu solicitud está pendiente. Te escribiremos para coordinar la visita.";

    public static string VisitFeeDiscountNote => "Si decides proceder con la reparación luego de una cotización, este monto se descuenta.";

    public static string OrderReceivedCancelNote(bool hasAppointment)
        => hasAppointment ? "Puedes cancelar desde ese enlace hasta 6 horas antes de la cita." : "Desde ese enlace puedes ver el estado de tu orden.";

    public static string AppointmentUpdatedSubject(string kind) => kind switch
    {
        "Approved" => "Tu cita está aprobada",
        "Rejected" => "No podemos atender tu cita",
        _ => "Te proponemos otra hora",
    };

    public const string AppointmentUpdatedPreheader = "Hay novedades sobre tu cita.";

    public static string AppointmentUpdatedIntro(string kind) => kind switch
    {
        "Approved" => "Aprobamos tu cita. Te esperamos.",
        "Rejected" => "No podemos atender la hora que pediste.",
        _ => "No podemos llegar a la hora que pediste. ¿Te sirve esta otra? La apartamos para ti durante 24 horas.",
    };

    public static string AppointmentUpdatedButton(string kind) => kind == "Proposed" ? "Responder" : "Ver mi orden";

    public static string NewOrderSubject(string number, bool isStore = false) => isStore ? $"Nueva orden {number}" : $"Nueva solicitud {number}";

    public const string NewOrderStoreIntro = "Llegó una orden de electrónicos para recoger. La hora ya quedó apartada en el punto.";

    public static string ProofReceivedSubject(string number) => $"Comprobante recibido: orden {number}";
    public const string ProofReceivedPreheader = "Un cliente subió su comprobante de transferencia.";
    public const string ProofReceivedIntro = "El cliente subió su comprobante de transferencia. Revísalo y apruébalo, o recházalo con un motivo para que suba otro.";
    public const string ProofReceivedButton = "Revisar comprobante";

    public const string StoreOrderReleasedSubject = "Liberamos tu orden";
    public const string StoreOrderReleasedPreheader = "No recogiste tu orden a tiempo y la liberamos.";
    public const string StoreOrderReleasedIntro = "Tu orden se canceló porque no la recogiste dentro de las 48 horas siguientes a la hora elegida. Los productos volvieron a la tienda.";
    public const string StoreOrderReleasedNote = "Si todavía los quieres, puedes hacer una orden nueva. Si ya pagaste, escríbenos para revisarlo.";
    public const string NewOrderPreheader = "Llegó una solicitud de reparación.";
    public const string NewOrderButton = "Abrir el panel";

    public static string NewOrderIntro(bool hasAppointment)
        => hasAppointment ? "Llegó una solicitud de reparación con cita pendiente de aprobar." : "Llegó una solicitud de reparación sin cita: hay que coordinar la visita con el cliente.";

    public static string InvoiceIssuedSubject(string number) => $"Tu factura {number}";
    public const string InvoiceIssuedPreheader = "Adjuntamos tu factura en PDF.";
    public const string InvoiceIssuedIntro = "Adjuntamos tu factura en PDF. Gracias por confiar en nosotros.";
    public const string InvoiceIssuedNote = "Si algo no está bien, responde a este correo o escríbenos.";

    public static string Greeting(string? name) => string.IsNullOrWhiteSpace(name) ? "" : $"Hola, {name.Trim()}.";

    public static string ValidityPhrase(TimeSpan validFor)
    {
        static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

        if (validFor.TotalDays >= 1 && validFor.TotalHours % 24 == 0) return Plural((int)validFor.TotalDays, "día", "días");
        if (validFor.TotalHours >= 1 && validFor.TotalMinutes % 60 == 0) return Plural((int)validFor.TotalHours, "hora", "horas");
        return Plural(Math.Max(1, (int)Math.Round(validFor.TotalMinutes)), "minuto", "minutos");
    }

    public static string CreatePasswordValidity(TimeSpan validFor)
        => $"El enlace funciona durante {ValidityPhrase(validFor)} y se usa una sola vez.";

    /// <summary>«martes 22 de diciembre de 2026 a las 4:10 p. m.», en hora de Santo Domingo y reloj de 12 horas.</summary>
    public static string SpanishDateTime(DateTimeOffset moment)
    {
        string[] days = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];
        string[] months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

        var local = moment.ToOffset(Flt.Domain.SantoDomingoTime.Offset);
        var hour = local.Hour % 12 == 0 ? 12 : local.Hour % 12;
        var meridiem = local.Hour < 12 ? "a. m." : "p. m.";
        return $"{days[(int)local.DayOfWeek]} {local.Day} de {months[local.Month - 1]} de {local.Year} a las {hour}:{local.Minute:D2} {meridiem}";
    }

    public static string PasswordChangedWhen(DateTimeOffset changedAt)
        => $"La contraseña de tu cuenta en el panel cambió el {SpanishDateTime(changedAt)}"; // «p. m.» ya termina en punto
}
