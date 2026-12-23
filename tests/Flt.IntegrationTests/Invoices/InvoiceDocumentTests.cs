using System.Net;
using System.Text;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Invoices;

/// <summary>FAC-09: la factura llega por correo en PDF y el PDF muestra los datos del negocio y la dirección completa (solo ahí).</summary>
public class InvoiceDocumentTests : InvoiceTestBase
{
    private const string Address = "Calle Las Carreras 29, Santo Domingo Este";

    private static async Task SetBusiness(OrdersApi api, string address = Address)
    {
        var response = await Send(api, HttpMethod.Put, "/v1/panel/business",
            new { name = "FLT Technologies", email = "hola@flt.example", phone = "829-780-8056", whatsApp = "18297808056", invoiceAddress = address }, "Administrator");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<byte[]> Pdf(OrdersApi api, Guid id)
    {
        var response = await Send(api, HttpMethod.Get, $"{Invoices}/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static Task<int> Emails(OrdersApi api)
        => Query(api, db => db.OutgoingEmails.CountAsync(e => e.Template == EmailTemplate.InvoiceIssued));

    [Fact]
    public async Task FAC_09_the_pdf_shows_the_number_the_customer_the_lines_the_totals_and_the_business_address()
    {
        using var api = await CreateOrders();
        await SetBusiness(api);
        var id = await Issued(api, 3580m, b => b["lines"] = new[] { Line("Cable HDMI", 2, 1500m), Line("Conector", 1, 580m) });
        await Pay(api, id, 2000m);

        var pdf = await Pdf(api, id);

        Assert.StartsWith("%PDF-", Text(pdf));
        foreach (var expected in new[]
                 {
                     "FLT Technologies", "hola@flt.example", "829-780-8056", Address, "0001", "Marta Ruiz", "marta@correo.com", "829-555-0101",
                     "Cable HDMI", "RD$3,580", "RD$2,000", "RD$1,580", "Pago parcial", "Se vende sin garant", "no es un comprobante fiscal",
                 })
            Assert.Contains(expected, Text(pdf));
    }

    [Fact]
    public async Task FAC_09_the_pdf_keeps_the_business_data_of_the_day_it_was_issued()
    {
        using var api = await CreateOrders();
        await SetBusiness(api);
        var id = await Issued(api);
        await SetBusiness(api, "Avenida Nueva 1, Santiago");

        var text = Text(await Pdf(api, id));

        Assert.Contains(Address, text);
        Assert.DoesNotContain("Avenida Nueva", text);
    }

    [Fact]
    public async Task FAC_09_only_an_issued_invoice_has_a_pdf_and_only_with_a_session()
    {
        using var api = await CreateOrders();
        var draft = await NewDraftId(api);
        var issued = await Issued(api);

        var response = await Send(api, HttpMethod.Get, $"{Invoices}/{draft}/pdf");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(response));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.GetAsync($"{Invoices}/{issued}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Get, $"{Invoices}/{issued}/pdf", role: "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(api, HttpMethod.Get, $"{Invoices}/{Guid.NewGuid()}/pdf")).StatusCode);
    }

    [Fact]
    public async Task FAC_09_sending_an_issued_invoice_gives_the_customer_an_email_with_the_pdf_and_the_business_data()
    {
        using var api = await CreateOrders();
        await SetBusiness(api);
        var id = await Issued(api, 2500m);

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/send");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var queued = await Query(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.InvoiceIssued).ToListAsync());
        var email = Assert.Single(queued);
        Assert.Equal("marta@correo.com", email.Recipient);
        Assert.Equal(id, email.ReferenceId);

        using var scope = api.Factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetServices<IEmailModelProvider>().Single(p => p.Template == EmailTemplate.InvoiceIssued);
        var rendered = await new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).RenderAsync(await provider.BuildAsync(email));

        Assert.Equal("Tu factura 0001", rendered.Subject);
        var attachment = Assert.IsType<EmailAttachment>(rendered.Attachment);
        Assert.Equal("factura-0001.pdf", attachment.FileName);
        Assert.Equal("application/pdf", attachment.ContentType);
        Assert.Contains(Address, Text(attachment.Content));
        foreach (var expected in new[] { "Marta", "0001", "RD$2,500", "FLT Technologies", "hola@flt.example", "829-780-8056" })
        {
            Assert.Contains(expected, rendered.Html);
            Assert.Contains(expected, rendered.Text);
        }

        // La dirección completa solo aparece en la factura (TAR-07).
        Assert.DoesNotContain("Las Carreras", rendered.Html);
        Assert.DoesNotContain("Las Carreras", rendered.Text);
    }

    [Fact]
    public async Task FAC_09_a_draft_or_a_voided_invoice_is_not_sent()
    {
        using var api = await CreateOrders();
        var draft = await NewDraftId(api);
        var voided = await Issued(api);
        await Send(api, HttpMethod.Post, $"{Invoices}/{voided}/void", new { reason = "Duplicada" });

        foreach (var id in new[] { draft, voided })
        {
            var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/send");
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }

        Assert.Equal(0, await Emails(api));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Post, $"{Invoices}/{draft}/send", role: "Salesperson")).StatusCode);
    }
}
