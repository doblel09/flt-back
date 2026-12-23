using Flt.Application.Emails;
using Flt.Application.Invoices;
using Flt.Domain;

namespace Flt.Infrastructure.Invoices;

/// <summary>«Tu factura»: se arma al enviar, con la factura ya emitida y su PDF (FAC-09).</summary>
public sealed class InvoiceIssuedModelProvider(IInvoiceDocumentBuilder documents) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.InvoiceIssued;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var document = await documents.BuildAsync(email.ReferenceId, cancellationToken);
        var m = document.Model;
        return new InvoiceIssuedModel
        {
            Name = m.CustomerName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
            InvoiceNumber = m.Number,
            Total = InvoiceTexts.Money(m.Total),
            Balance = m.Balance > 0 ? InvoiceTexts.Money(m.Balance) : null,
            BusinessName = m.BusinessName,
            BusinessEmail = m.BusinessEmail,
            BusinessPhone = m.BusinessPhone,
            Attachment = new EmailAttachment(document.FileName, "application/pdf", document.Pdf),
        };
    }
}
