using System.Text.Encodings.Web;
using System.Text.Unicode;
using Flt.Application.Emails;
using Flt.Emails.Templates;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.Emails;

/// <summary>Genera el HTML con componentes de Blazor y el texto con su versión plana.</summary>
public sealed class BlazorEmailRenderer : IEmailRenderer
{
    private readonly IServiceProvider _services;
    private readonly ILoggerFactory _loggerFactory;

    public BlazorEmailRenderer(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        // Escapa lo peligroso (< > & " ') pero deja las letras con tilde como son, sin &#xE1;.
        _services = new ServiceCollection()
            .AddSingleton(loggerFactory)
            .AddSingleton(HtmlEncoder.Create(UnicodeRanges.All))
            .BuildServiceProvider();
    }

    public async Task<RenderedEmail> RenderAsync(IEmailModel model, CancellationToken cancellationToken = default)
    {
        var missing = model.MissingFields();
        if (missing.Count > 0) throw new InvalidEmailModelException(missing);

        return model switch
        {
            CreatePasswordModel m => new RenderedEmail(
                EmailContent.CreatePasswordSubject, await HtmlOf<CreatePasswordEmail>(m), EmailText.CreatePassword(m)),
            PasswordChangedModel m => new RenderedEmail(
                EmailContent.PasswordChangedSubject, await HtmlOf<PasswordChangedEmail>(m), EmailText.PasswordChanged(m)),
            OrderReceivedModel m => new RenderedEmail(
                EmailContent.OrderReceivedSubjectOf(m.IsStore), await HtmlOf<OrderReceivedEmail>(m), EmailText.OrderReceived(m)),
            AppointmentUpdatedModel m => new RenderedEmail(
                EmailContent.AppointmentUpdatedSubject(m.Kind), await HtmlOf<AppointmentUpdatedEmail>(m), EmailText.AppointmentUpdated(m)),
            NewOrderModel m => new RenderedEmail(
                EmailContent.NewOrderSubject(m.OrderNumber, m.IsStore), await HtmlOf<NewOrderEmail>(m), EmailText.NewOrder(m)),
            ProofReceivedModel m => new RenderedEmail(
                EmailContent.ProofReceivedSubject(m.OrderNumber), await HtmlOf<ProofReceivedEmail>(m), EmailText.ProofReceived(m)),
            StoreOrderReleasedModel m => new RenderedEmail(
                EmailContent.StoreOrderReleasedSubject, await HtmlOf<StoreOrderReleasedEmail>(m), EmailText.StoreOrderReleased(m)),
            InvoiceIssuedModel m => new RenderedEmail(
                EmailContent.InvoiceIssuedSubject(m.InvoiceNumber), await HtmlOf<InvoiceIssuedEmail>(m), EmailText.InvoiceIssued(m), m.Attachment),
            _ => throw new NotSupportedException($"No hay plantilla para el modelo {model.GetType().Name}."),
        };
    }

    private async Task<string> HtmlOf<TComponent>(object model) where TComponent : IComponent
    {
        await using var renderer = new HtmlRenderer(_services, _loggerFactory);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<TComponent>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Model"] = model }));
            return output.ToHtmlString();
        });
    }
}
