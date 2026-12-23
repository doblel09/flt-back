using System.Net;
using System.Text.Json;
using Flt.Domain;
using Flt.Domain.Files;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>TIE-03 (026): el cliente sube el comprobante de su transferencia con el enlace de su orden.</summary>
public class PaymentProofUploadTests : ProofTestBase
{
    // ---- formatos válidos ----

    [Fact]
    public async Task TIE_03_a_valid_image_is_accepted_and_the_tracking_shows_it_waiting_for_review()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        var before = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.True(before.GetProperty("proof").GetProperty("canUpload").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("proof").GetProperty("status").ValueKind);

        var tracking = await UploadOk(api, order.Code, Png(), "transferencia.png", "image/png");

        var proof = tracking.GetProperty("proof");
        Assert.Equal(("PendingReview", true), (proof.GetProperty("status").GetString(), proof.GetProperty("canUpload").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, proof.GetProperty("rejectionReason").ValueKind);
        var stored = Assert.Single(await ProofFiles(api));
        Assert.Equal(("image/png", FilePurpose.PaymentProof, true), (stored.ContentType, stored.Purpose, stored.IsPrivate));
        Assert.StartsWith("payment-proofs/", stored.Key);
        Assert.True(api.Storage.Objects.ContainsKey(stored.Key));
        var row = Assert.Single(await ProofsOf(api, order.Id));
        Assert.Equal((ProofStatus.PendingReview, stored.Id), (row.Status, row.FileId));
        Assert.Equal(("PaymentProof", row.Id), (stored.OwnerKind, stored.OwnerId));
    }

    [Fact]
    public async Task TIE_03_a_valid_pdf_is_accepted_and_kept_as_it_came()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        var pdf = Pdf(2000);

        var tracking = await UploadOk(api, order.Code, pdf, "transferencia.pdf", "application/pdf");

        Assert.Equal("PendingReview", tracking.GetProperty("proof").GetProperty("status").GetString());
        var stored = Assert.Single(await ProofFiles(api));
        Assert.Equal(("application/pdf", pdf.Length), (stored.ContentType, (int)stored.Size));
        Assert.EndsWith(".pdf", stored.Key);
        Assert.Equal(pdf, api.Storage.Objects[stored.Key]);
        Assert.Equal("application/pdf", api.Storage.ContentTypes[stored.Key]);
    }

    [Fact]
    public async Task TIE_03_a_jpeg_named_pdf_is_accepted_because_the_content_decides()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        // Un JPG con nombre .pdf y tipo equivocado se acepta: manda el contenido.
        var tracking = await UploadOk(api, order.Code, Jpeg(), "foto.pdf", "application/octet-stream");

        Assert.Equal("PendingReview", tracking.GetProperty("proof").GetProperty("status").GetString());
        Assert.Equal("image/jpeg", Assert.Single(await ProofFiles(api)).ContentType);
    }

    // ---- por contenido ----

    [Theory]
    [InlineData("executable", "factura.pdf", "application/pdf")]
    [InlineData("executable", "foto.jpg", "image/jpeg")]
    [InlineData("text", "comprobante.pdf", "application/pdf")]
    [InlineData("text", "comprobante.jpg", "image/jpeg")]
    [InlineData("text", "comprobante.png", "image/png")]
    [InlineData("truncated-pdf", "comprobante.pdf", "application/pdf")]
    [InlineData("empty", "comprobante.pdf", "application/pdf")]
    [InlineData("broken-png", "comprobante.png", "image/png")]
    public async Task TIE_03_a_file_that_is_not_an_image_or_a_pdf_inside_is_rejected_whatever_its_name_or_type(string kind, string fileName, string contentType)
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        byte[] content = kind switch
        {
            "executable" => Executable(),
            "text" => Text(),
            "truncated-pdf" => Pdf(500)[..300],
            "broken-png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3],
            _ => [],
        };

        var response = await UploadProof(api, order.Code, content, fileName, contentType);

        Assert.Equal((HttpStatusCode.BadRequest, "ARCHIVO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await ProofsOf(api, order.Id));
        Assert.Empty(await ProofFiles(api));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task TIE_03_a_pdf_with_active_content_is_rejected_and_nothing_is_stored()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        var active = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog/OpenAction<</S/JavaScript/JS(app.alert(1))>>>>endobj\ntrailer<<>>\n%%EOF\n");

        var response = await UploadProof(api, order.Code, active, "recibo.pdf", "application/pdf");

        Assert.Equal((HttpStatusCode.BadRequest, "ARCHIVO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await ProofsOf(api, order.Id));
        Assert.Empty(await ProofFiles(api));
        Assert.Empty(api.Storage.Objects);
    }

    [Fact]
    public async Task TIE_03_a_pdf_is_still_not_a_photo_for_the_other_uploads()
    {
        using var api = await CreateStore();
        var form = new MultipartFormDataContent { { new ByteArrayContent(Pdf(300)) { Headers = { ContentType = new("application/pdf") } }, "file", "x.pdf" } };

        var response = await api.Client.PostAsync("/v1/files", form);

        Assert.Equal((HttpStatusCode.BadRequest, "ARCHIVO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await Query(api, db => db.Files.ToListAsync()));
    }

    [Fact]
    public async Task TIE_03_more_than_10_MB_is_rejected_and_exactly_10_MB_is_accepted()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        const int tenMegabytes = 10 * 1024 * 1024;

        var tooBig = await UploadProof(api, order.Code, Pdf(tenMegabytes + 1), "grande.pdf", "application/pdf");

        Assert.Equal((HttpStatusCode.BadRequest, "ARCHIVO_DEMASIADO_GRANDE"), (tooBig.StatusCode, await Code(tooBig)));
        Assert.Empty(await ProofFiles(api));

        var justRight = await UploadProof(api, order.Code, Pdf(tenMegabytes), "justo.pdf", "application/pdf");

        Assert.Equal(HttpStatusCode.OK, justRight.StatusCode);
        Assert.Equal(tenMegabytes, Assert.Single(await ProofFiles(api)).Size);
    }

    [Fact]
    public async Task TIE_03_a_request_without_a_file_is_a_400()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        var response = await UploadProof(api, order.Code, null);

        Assert.Equal((HttpStatusCode.BadRequest, "ARCHIVO_FALTANTE"), (response.StatusCode, await Code(response)));
    }

    [Fact]
    public async Task TIE_03_when_the_storage_is_down_the_upload_fails_and_nothing_is_left()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        api.Storage.Fails = true;

        var response = await UploadProof(api, order.Code, Png());

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "ALMACENAMIENTO_NO_DISPONIBLE"), (response.StatusCode, await Code(response)));
        Assert.Empty(await ProofsOf(api, order.Id));
        Assert.Empty(await ProofFiles(api));
    }

    // ---- qué órdenes ----

    [Fact]
    public async Task TIE_03_a_cash_order_does_not_take_a_proof()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;

        var tracking = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal(JsonValueKind.Null, tracking.GetProperty("proof").ValueKind);
        var response = await UploadProof(api, order.Code, Png());

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await ProofFiles(api));
    }

    [Fact]
    public async Task TIE_03_a_cancelled_or_delivered_order_does_not_take_a_proof()
    {
        var (api, _, cancelled) = await TransferOrder();
        using var _api = api;
        var point = await NewPoint(api, 2, name: "Otro punto");
        var phone = await NewElectronic(api, "Otro teléfono", 1000m, 3);
        var delivered = await PlaceStore(api, point, [Item(phone)], "11:00", b => b["paymentMethod"] = "Transfer");
        await UploadOk(api, delivered.Code);
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, delivered.Id), new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, delivered.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, cancelled.Code, "/appointment")).StatusCode);

        foreach (var code in new[] { cancelled.Code, delivered.Code })
        {
            var response = await UploadProof(api, code, Png());
            Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
            Assert.False((await Json(await Track(api, HttpMethod.Get, code))).GetProperty("proof").GetProperty("canUpload").GetBoolean());
        }

        Assert.Single(await ProofFiles(api)); // solo el que se aprobó antes de entregar
    }

    [Fact]
    public async Task TIE_03_an_unknown_link_is_a_404()
    {
        using var api = await CreateStore();

        var response = await UploadProof(api, "no-existe", Png());

        Assert.Equal((HttpStatusCode.NotFound, "ORDEN_NO_ENCONTRADA"), (response.StatusCode, await Code(response)));
    }

    [Fact]
    public async Task TIE_03_a_code_longer_than_64_characters_is_a_404()
    {
        using var api = await CreateStore();

        var response = await UploadProof(api, new string('a', 65), Png());

        Assert.Equal((HttpStatusCode.NotFound, "ORDEN_NO_ENCONTRADA"), (response.StatusCode, await Code(response)));
    }

    [Fact]
    public async Task TIE_03_the_upload_needs_no_session_and_is_limited_like_the_other_order_requests()
    {
        var api = await CreateOrders(s => { s["RateLimits:Orders:PermitLimit"] = "2"; s["RateLimits:Orders:WindowSeconds"] = "3600"; });
        using var _api = api;
        await NewAccount(api);
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        var order = await PlaceStore(api, point, [Item(phone)], change: b => b["paymentMethod"] = "Transfer"); // gasta 1 de 2

        Assert.Equal(HttpStatusCode.OK, (await UploadProof(api, order.Code, Png())).StatusCode); // gasta la 2.ª
        var limited = await UploadProof(api, order.Code, Png());

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("DEMASIADAS_SOLICITUDES", await Code(limited));
    }

    // ---- reemplazo y repetición ----

    [Fact]
    public async Task TIE_03_a_new_upload_replaces_the_pending_one_and_deletes_the_old_file()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code, Png(10, 10), "uno.png");
        var first = Assert.Single(await ProofFiles(api));

        await UploadOk(api, order.Code, Pdf(800), "dos.pdf", "application/pdf");

        var second = Assert.Single(await ProofFiles(api));
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("application/pdf", second.ContentType);
        var proof = Assert.Single(await ProofsOf(api, order.Id));
        Assert.Equal((ProofStatus.PendingReview, second.Id), (proof.Status, proof.FileId));
        Assert.False(api.Storage.Objects.ContainsKey(first.Key));
        Assert.True(api.Storage.Objects.ContainsKey(second.Key));
        Assert.Single(api.Storage.Objects);
    }

    [Fact]
    public async Task TIE_03_after_a_rejection_the_customer_uploads_another_and_the_history_stays()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, order.Id), new { approve = false, reason = "El monto no coincide" })).StatusCode);

        var rejected = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal(("Rejected", "El monto no coincide", true), (rejected.GetProperty("proof").GetProperty("status").GetString(),
            rejected.GetProperty("proof").GetProperty("rejectionReason").GetString(), rejected.GetProperty("proof").GetProperty("canUpload").GetBoolean()));

        var tracking = await UploadOk(api, order.Code, Pdf(900), "nuevo.pdf", "application/pdf");

        Assert.Equal(("PendingReview", JsonValueKind.Null), (tracking.GetProperty("proof").GetProperty("status").GetString(), tracking.GetProperty("proof").GetProperty("rejectionReason").ValueKind));
        var rows = await ProofsOf(api, order.Id);
        Assert.Equal([ProofStatus.Rejected, ProofStatus.PendingReview], rows.Select(r => r.Status).ToArray());
        Assert.Equal(2, (await ProofFiles(api)).Length); // el rechazado se conserva como historial
    }

    [Fact]
    public async Task TIE_03_once_a_proof_is_approved_no_other_is_accepted()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, order.Id), new { approve = true })).StatusCode);

        var response = await UploadProof(api, order.Code, Png(30, 30));

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        var proof = (await Json(await Track(api, HttpMethod.Get, order.Code))).GetProperty("proof");
        Assert.Equal(("Approved", false), (proof.GetProperty("status").GetString(), proof.GetProperty("canUpload").GetBoolean()));
        Assert.Single(await ProofFiles(api));
    }

    // ---- correo al área ----

    [Fact]
    public async Task TIE_03_the_store_area_gets_the_ProofReceived_email_and_nobody_else()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        await UploadOk(api, order.Code);

        // Vendedor y administrador activos; ni el técnico, ni el cliente.
        Assert.Equal([ApiFactory_Admin, ApiFactory_Salesperson], await EmailRecipients(api, EmailTemplate.ProofReceived));
        var queued = await Query(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.ProofReceived).ToListAsync());
        Assert.All(queued, e => Assert.Equal((EmailReferenceType.Order, order.Id), (e.ReferenceType, e.ReferenceId)));
    }

    [Fact]
    public async Task TIE_03_the_intercom_area_gets_the_email_for_an_equipment_order()
    {
        var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "1000");
        using var _api = api;
        var product = await NewProduct(api);
        await NewAccount(api);
        var order = await PlaceOrder(api, [Item(product)], change: b => b["paymentMethod"] = "Transfer");

        await UploadOk(api, order.Code);

        Assert.Equal([ApiFactory_Admin, ApiFactory_Technician], await EmailRecipients(api, EmailTemplate.ProofReceived));
    }

    [Fact]
    public async Task TIE_03_every_upload_queues_the_email_again()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);

        await UploadOk(api, order.Code, Pdf(600), "otro.pdf", "application/pdf");

        Assert.Equal(4, (await EmailRecipients(api, EmailTemplate.ProofReceived)).Length);
    }

    [Fact]
    public async Task TIE_03_the_email_renders_with_the_order_the_customer_and_the_panel_link()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);
        var queued = (await Query(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.ProofReceived).ToListAsync())).First();
        using var scope = api.Factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetServices<Flt.Application.Emails.IEmailModelProvider>().Single(p => p.Template == EmailTemplate.ProofReceived);

        var mail = await new Flt.Emails.BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).RenderAsync(await provider.BuildAsync(queued));

        Assert.Equal("Comprobante recibido: orden 0001", mail.Subject);
        foreach (var text in new[] { "Orden: 0001", "Cliente: Ana Pérez", "Servicio: Compra de electrónicos", "Total: RD$37,000", $"/panel/ordenes/{order.Id}" })
            Assert.Contains(text, mail.Text);
        Assert.Contains("Ana Pérez", mail.Html);
        Assert.Contains("Revisar comprobante", mail.Html);
    }

    // ---- auditoría ----

    [Fact]
    public async Task TIE_03_the_upload_is_recorded_in_the_history()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);

        var proof = Assert.Single(await ProofsOf(api, order.Id));
        var entries = await Query(api, db => db.AuditEntries.AsNoTracking().Where(a => a.EntityType == "PaymentProof").ToListAsync());

        var entry = Assert.Single(entries);
        Assert.Equal((proof.Id.ToString(), "Uploaded", "PendingReview"), (entry.EntityId, entry.Action, entry.NewValue));
    }

    private const string ApiFactory_Admin = Flt.IntegrationTests.Support.ApiFactory.AdministratorEmail;
    private const string ApiFactory_Salesperson = Flt.IntegrationTests.Support.ApiFactory.SalespersonEmail;
    private const string ApiFactory_Technician = Flt.IntegrationTests.Support.ApiFactory.TechnicianEmail;
}
