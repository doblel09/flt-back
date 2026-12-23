using Flt.Application.Emails;
using Flt.Emails;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flt.UnitTests.Emails;

/// <summary>TIE-03 (026): el correo «Comprobante recibido» para el equipo del área.</summary>
public class ProofReceivedEmailTests
{
    private static ProofReceivedModel Model() => new()
    {
        OrderNumber = "0007", CustomerName = "Ana Pérez", Service = "Compra de electrónicos", Total = "RD$37,000", PanelLink = "https://www.flt.example/panel/ordenes/abc",
    };

    [Fact]
    public void A_complete_model_has_nothing_missing() => Assert.Empty(Model().MissingFields());

    [Fact]
    public void Every_required_field_is_reported_and_the_total_is_optional()
    {
        var model = new ProofReceivedModel { OrderNumber = "", CustomerName = " ", Service = "", PanelLink = "" };

        Assert.Equal(["OrderNumber", "CustomerName", "Service", "PanelLink"], model.MissingFields());
        Assert.Empty((Model() with { Total = null }).MissingFields());
    }

    [Fact]
    public async Task It_renders_html_and_text_with_the_order_the_customer_and_the_panel_link()
    {
        var mail = await new BlazorEmailRenderer(NullLoggerFactory.Instance).RenderAsync(Model());

        Assert.Equal("Comprobante recibido: orden 0007", mail.Subject);
        foreach (var text in new[] { "Ana Pérez", "0007", "RD$37,000", "Revisar comprobante", "https://www.flt.example/panel/ordenes/abc" })
        {
            Assert.Contains(text, mail.Html);
            Assert.Contains(text, mail.Text);
        }
    }

    [Fact]
    public async Task It_escapes_what_the_customer_wrote()
    {
        var mail = await new BlazorEmailRenderer(NullLoggerFactory.Instance).RenderAsync(Model() with { CustomerName = "<script>alert(1)</script>" });

        Assert.DoesNotContain("<script>", mail.Html);
    }

    [Fact]
    public async Task A_model_with_missing_data_is_not_rendered()
        => await Assert.ThrowsAsync<InvalidEmailModelException>(() => new BlazorEmailRenderer(NullLoggerFactory.Instance).RenderAsync(Model() with { OrderNumber = "" }));
}
