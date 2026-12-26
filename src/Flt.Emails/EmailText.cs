using Flt.Application.Emails;
using Flt.Emails.Templates;

namespace Flt.Emails;

/// <summary>La versión de solo texto de cada correo (COR-03). Sigue docs/diseno/html/correo-solo-texto.html. Nada se escapa: es texto plano.</summary>
internal static class EmailText
{
    public static string CreatePassword(CreatePasswordModel model) => Compose(
        EmailContent.CreatePasswordSubject,
        EmailContent.Greeting(model.Name),
        "Recibimos una solicitud para cambiar la\ncontraseña de tu cuenta en el panel.",
        $"{EmailContent.CreatePasswordButton}:\n{model.Link}",
        EmailContent.CreatePasswordValidity(model.ValidFor),
        "Si no lo pediste, ignora este correo. Tu\ncontraseña no cambiará.");

    public static string PasswordChanged(PasswordChangedModel model) => Compose(
        EmailContent.PasswordChangedSubject,
        EmailContent.Greeting(model.Name),
        EmailContent.PasswordChangedWhen(model.ChangedAt),
        EmailContent.PasswordChangedSessions,
        EmailContent.PasswordChangedWasNotYouQuestion + EmailContent.PasswordChangedWasNotYouAnswer);

    public static string OrderReceived(OrderReceivedModel model) => Compose(
        EmailContent.OrderReceivedSubjectOf(model.IsStore),
        EmailContent.Greeting(model.Name),
        model.IsStore ? EmailContent.OrderReceivedStoreIntro : EmailContent.OrderReceivedIntro(model.Appointment is not null),
        string.Join("\n", new[]
        {
            $"Orden: {model.OrderNumber}",
            $"Servicio: {model.Service}",
            model.Appointment is null ? "" : $"Cita: {model.Appointment}",
            model.IsStore ? $"Para recoger: {model.PickupAt}" : "",
            model.IsStore ? $"Punto: {model.PickupPoint}" : "",
            model.IsStore ? $"Pago: {model.Payment}" : $"Dirección: {model.Address}",
            model.ApartmentCount is null ? "" : $"Apartamentos del edificio: {model.ApartmentCount}",
            model.Channel is null ? "" : $"Canal: {model.Channel}",
            model.Total is null ? "" : $"{(model.IsEquipment || model.IsStore ? "Total de tu compra" : "Pagas después de recibir la visita")}: {model.Total}",
            model.Total is null || model.IsEquipment || model.IsStore ? "" : EmailContent.VisitFeeDiscountNote,
        }.Where(l => l.Length > 0)),
        $"{EmailContent.OrderReceivedButton}:\n{model.OrderLink}",
        model.IsStore ? EmailContent.OrderReceivedStoreCancelNote(model.Payment == "Transferencia") : EmailContent.OrderReceivedCancelNote(model.Appointment is not null));

    public static string AppointmentUpdated(AppointmentUpdatedModel model) => Compose(
        EmailContent.AppointmentUpdatedSubject(model.Kind),
        EmailContent.Greeting(model.Name),
        EmailContent.AppointmentUpdatedIntro(model.Kind),
        string.Join("\n", new[]
        {
            $"Orden: {model.OrderNumber}",
            model.RequestedAppointment is null ? "" : $"Hora que pediste: {model.RequestedAppointment}",
            $"{(model.Kind == "Proposed" ? "Hora propuesta" : "Cita")}: {model.Appointment}",
            model.Reason is null ? "" : $"Motivo: {model.Reason}",
        }.Where(l => l.Length > 0)),
        $"{EmailContent.AppointmentUpdatedButton(model.Kind)}:\n{model.OrderLink}");

    public static string NewOrder(NewOrderModel model) => Compose(
        EmailContent.NewOrderSubject(model.OrderNumber, model.IsStore),
        model.IsStore ? EmailContent.NewOrderStoreIntro : EmailContent.NewOrderIntro(model.Appointment is not null),
        string.Join("\n", new[]
        {
            $"Orden: {model.OrderNumber}",
            $"Cliente: {model.CustomerName}",
            $"Celular: {model.Phone}",
            model.Equipment is null ? $"Marca: {model.Brand}" : $"Equipos: {model.Equipment}",
            model.Equipment is null ? $"Síntomas: {model.Symptoms}" : "",
            model.IsStore ? $"Recoge: {model.PickupAt}" : "",
            model.IsStore ? $"Punto: {model.PickupPoint}" : "",
            model.IsStore ? $"Pago: {model.Payment}" : $"Dirección: {model.Address}",
            model.ApartmentCount is null ? "" : $"Apartamentos del edificio: {model.ApartmentCount}",
            model.Appointment is null ? "" : $"Cita: {model.Appointment}",
            model.Total is null ? "" : $"{(model.Equipment is null ? "Cobro de la visita" : "Total")}: {model.Total}",
        }.Where(l => l.Length > 0)),
        $"{EmailContent.NewOrderButton}:\n{model.PanelLink}");

    public static string ProofReceived(ProofReceivedModel model) => Compose(
        EmailContent.ProofReceivedSubject(model.OrderNumber),
        EmailContent.ProofReceivedIntro,
        string.Join("\n", new[]
        {
            $"Orden: {model.OrderNumber}",
            $"Cliente: {model.CustomerName}",
            $"Servicio: {model.Service}",
            model.Total is null ? "" : $"Total: {model.Total}",
        }.Where(l => l.Length > 0)),
        $"{EmailContent.ProofReceivedButton}:\n{model.PanelLink}");

    public static string StoreOrderReleased(StoreOrderReleasedModel model) => Compose(
        EmailContent.StoreOrderReleasedSubject,
        EmailContent.Greeting(model.Name),
        EmailContent.StoreOrderReleasedIntro,
        string.Join("\n", new[]
        {
            $"Orden: {model.OrderNumber}",
            $"Productos: {model.Products}",
            $"Hora de recogida: {model.PickupAt}",
            $"Punto: {model.PickupPoint}",
        }),
        EmailContent.StoreOrderReleasedNote);

    public static string InvoiceIssued(InvoiceIssuedModel model) => Compose(
        EmailContent.InvoiceIssuedSubject(model.InvoiceNumber),
        EmailContent.Greeting(model.Name),
        EmailContent.InvoiceIssuedIntro,
        string.Join("\n", new[]
        {
            $"Factura: {model.InvoiceNumber}",
            $"Total: {model.Total}",
            model.Balance is null ? "" : $"Saldo pendiente: {model.Balance}",
            $"Negocio: {model.BusinessName}",
            model.BusinessEmail is null ? "" : $"Correo: {model.BusinessEmail}",
            model.BusinessPhone is null ? "" : $"Teléfono: {model.BusinessPhone}",
        }.Where(l => l.Length > 0)),
        EmailContent.InvoiceIssuedNote);

    private static string Compose(string title, params string[] paragraphs)
    {
        var parts = new List<string> { "FLT TECHNOLOGIES", title };
        parts.AddRange(paragraphs.Where(p => p.Length > 0));
        parts.Add($"--\n{EmailContent.FooterLine1}\n{EmailContent.FooterLine2}");
        return string.Join("\n\n", parts) + "\n";
    }
}
