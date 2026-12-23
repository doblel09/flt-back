using System.Net;
using System.Text.Json;
using Flt.Domain;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Orders;

/// <summary>TIE-03 (026): el vendedor del área aprueba o rechaza el comprobante, con permisos por tipo de orden y sin mostrar el archivo al público.</summary>
public class PaymentProofVerificationTests : ProofTestBase
{
    private static async Task<(OrdersApi Api, Placed Order, Guid ProofId)> Uploaded()
    {
        var (api, _, order) = await TransferOrder();
        await UploadOk(api, order.Code);
        return (api, order, await ProofIdOf(api, order.Id));
    }

    // ---- rechazar ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TIE_03_rejecting_without_a_reason_is_refused_and_the_proof_stays_pending(string? reason)
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var response = await Verify(api, proofId, new { approve = false, reason });

        Assert.Equal((HttpStatusCode.BadRequest, "MOTIVO_REQUERIDO"), (response.StatusCode, await Code(response)));
        var proof = Assert.Single(await ProofsOf(api, order.Id));
        Assert.Equal((ProofStatus.PendingReview, null), (proof.Status, proof.RejectionReason));
        Assert.Empty(await PaymentsOf(api, order.Id));
        Assert.Equal("PendingReview", (await Json(await Track(api, HttpMethod.Get, order.Code))).GetProperty("proof").GetProperty("status").GetString());
    }

    [Fact]
    public async Task TIE_03_a_reason_of_more_than_300_letters_is_refused_and_300_is_accepted()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var tooLong = await Verify(api, proofId, new { approve = false, reason = new string('a', 301) });

        Assert.Equal((HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA"), (tooLong.StatusCode, await Code(tooLong)));
        Assert.Equal(ProofStatus.PendingReview, Assert.Single(await ProofsOf(api, order.Id)).Status);

        var exact = await Verify(api, proofId, new { approve = false, reason = new string('b', 300) });

        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
        Assert.Equal(300, Assert.Single(await ProofsOf(api, order.Id)).RejectionReason!.Length);
    }

    [Fact]
    public async Task TIE_03_rejecting_with_a_reason_keeps_the_history_and_tells_the_customer_why()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var response = await Verify(api, proofId, new { approve = false, reason = "  Falta la fecha de la transferencia  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        var proof = detail.GetProperty("proof");
        Assert.Equal(("Rejected", "Falta la fecha de la transferencia"), (proof.GetProperty("status").GetString(), proof.GetProperty("rejectionReason").GetString()));
        Assert.NotEqual(JsonValueKind.Null, proof.GetProperty("verifiedAt").ValueKind);
        Assert.Equal("Pending", detail.GetProperty("status").GetString());
        Assert.Empty(await PaymentsOf(api, order.Id));
        var customer = (await Json(await Track(api, HttpMethod.Get, order.Code))).GetProperty("proof");
        Assert.Equal(("Rejected", "Falta la fecha de la transferencia", true), (customer.GetProperty("status").GetString(), customer.GetProperty("rejectionReason").GetString(), customer.GetProperty("canUpload").GetBoolean()));
        var entry = await Query(api, db => db.AuditEntries.AsNoTracking().SingleAsync(a => a.EntityType == "PaymentProof" && a.Action == "Rejected"));
        Assert.Equal(("PendingReview", "Falta la fecha de la transferencia"), (entry.OldValue, entry.NewValue));
    }

    [Fact]
    public async Task TIE_03_the_request_must_say_whether_it_approves()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var response = await Verify(api, proofId, new { reason = "x" });

        Assert.Equal((HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA"), (response.StatusCode, await Code(response)));
        Assert.Equal(ProofStatus.PendingReview, Assert.Single(await ProofsOf(api, order.Id)).Status);
    }

    // ---- aprobar ----

    [Fact]
    public async Task TIE_03_approving_a_store_proof_registers_one_transfer_payment_for_the_total_with_its_proof_id()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var response = await Verify(api, proofId, new { approve = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal("Approved", detail.GetProperty("proof").GetProperty("status").GetString());
        Assert.Equal("Pending", detail.GetProperty("status").GetString()); // sigue lista para recoger hasta entregarla
        var payment = Assert.Single(await PaymentsOf(api, order.Id));
        Assert.Equal((37000m, PaymentMethod.Transfer, proofId), (payment.Amount, payment.Method, payment.ProofId));
        var shown = Assert.Single(detail.GetProperty("payments").EnumerateArray());
        Assert.Equal((37000m, "Transfer"), (shown.GetProperty("amount").GetDecimal(), shown.GetProperty("method").GetString()));
        var proof = Assert.Single(await ProofsOf(api, order.Id));
        Assert.Equal((ProofStatus.Approved, true), (proof.Status, proof.VerifiedAtUtc is not null && proof.VerifiedById is not null));
        var entry = await Query(api, db => db.AuditEntries.AsNoTracking().SingleAsync(a => a.EntityType == "PaymentProof" && a.Action == "Approved"));
        Assert.Equal(("PendingReview", "Approved"), (entry.OldValue, entry.NewValue));
    }

    [Fact]
    public async Task TIE_03_a_proof_is_verified_only_once_whichever_way()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, proofId, new { approve = true })).StatusCode);

        foreach (var body in new object[] { new { approve = true }, new { approve = false, reason = "Tarde" } })
        {
            var again = await Verify(api, proofId, body);
            Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (again.StatusCode, await Code(again)));
        }

        Assert.Single(await PaymentsOf(api, order.Id));
        Assert.Equal(ProofStatus.Approved, Assert.Single(await ProofsOf(api, order.Id)).Status);
    }

    [Fact]
    public async Task TIE_03_a_rejected_proof_cannot_be_approved_afterwards()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, proofId, new { approve = false, reason = "Borroso" })).StatusCode);

        foreach (var body in new object[] { new { approve = true }, new { approve = false, reason = "Otra vez" } })
        {
            var again = await Verify(api, proofId, body);
            Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (again.StatusCode, await Code(again)));
        }

        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_03_approving_a_proof_of_an_equipment_order_registers_no_payment()
    {
        var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "1000");
        using var _api = api;
        var product = await NewProduct(api);
        await NewAccount(api);
        var order = await PlaceOrder(api, [Item(product)], change: b => b["paymentMethod"] = "Transfer");
        await UploadOk(api, order.Code);
        var proofId = await ProofIdOf(api, order.Id);

        var response = await Verify(api, proofId, new { approve = true }, "Technician");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Approved", (await Json(response)).GetProperty("proof").GetProperty("status").GetString());
        Assert.Empty(await PaymentsOf(api, order.Id)); // el pago inicial de equipos se registra aparte (022)
    }

    [Fact]
    public async Task TIE_03_a_proof_of_a_cancelled_order_cannot_be_verified()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, order.Code, "/appointment")).StatusCode);

        var response = await Verify(api, proofId, new { approve = true });

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_03_an_unknown_proof_is_a_404()
    {
        var (api, _, _) = await Uploaded();
        using var _api = api;

        var verify = await Verify(api, Guid.NewGuid(), new { approve = true });
        var file = await ProofFile(api, Guid.NewGuid());

        Assert.Equal((HttpStatusCode.NotFound, "COMPROBANTE_NO_ENCONTRADO"), (verify.StatusCode, await Code(verify)));
        Assert.Equal((HttpStatusCode.NotFound, "COMPROBANTE_NO_ENCONTRADO"), (file.StatusCode, await Code(file)));
    }

    // ---- permisos ----

    [Theory]
    [InlineData("Salesperson", true)]
    [InlineData("Administrator", true)]
    [InlineData("Technician", false)]
    public async Task TIE_03_only_the_electronics_area_verifies_the_proof_of_a_store_order(string role, bool allowed)
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var approve = await Verify(api, proofId, new { approve = true }, role);
        var file = await ProofFile(api, proofId, role);

        if (allowed)
        {
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (approve.StatusCode, file.StatusCode));
            return;
        }

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (approve.StatusCode, file.StatusCode));
        Assert.Equal("ACCESO_DENEGADO", await Code(approve));
        Assert.Equal(ProofStatus.PendingReview, Assert.Single(await ProofsOf(api, order.Id)).Status);
        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Theory]
    [InlineData("Technician", true)]
    [InlineData("Administrator", true)]
    [InlineData("Salesperson", false)]
    public async Task TIE_03_only_the_intercom_area_verifies_the_proof_of_an_equipment_order(string role, bool allowed)
    {
        var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "1000");
        using var _api = api;
        var product = await NewProduct(api);
        await NewAccount(api);
        var order = await PlaceOrder(api, [Item(product)], change: b => b["paymentMethod"] = "Transfer");
        await UploadOk(api, order.Code);
        var proofId = await ProofIdOf(api, order.Id);

        var approve = await Verify(api, proofId, new { approve = true }, role);
        var file = await ProofFile(api, proofId, role);

        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, approve.StatusCode);
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, file.StatusCode);
    }

    [Fact]
    public async Task TIE_03_nobody_without_a_session_can_verify_or_open_a_proof()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var verify = await Verify(api, proofId, new { approve = true }, role: null);
        var file = await ProofFile(api, proofId, role: null);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (verify.StatusCode, file.StatusCode));
        Assert.Equal(ProofStatus.PendingReview, Assert.Single(await ProofsOf(api, order.Id)).Status);
    }

    [Fact]
    public async Task TIE_03_the_detail_of_a_store_order_is_still_closed_to_the_technician_with_its_proof()
    {
        var (api, order, _) = await Uploaded();
        using var _api = api;

        var response = await Panel(api, HttpMethod.Get, $"/{order.Id}", role: "Technician");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- el archivo ----

    [Fact]
    public async Task TIE_03_the_panel_gets_a_temporary_url_for_the_file_with_the_session_of_the_area()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;

        var response = await ProofFile(api, proofId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        var body = await Json(response);
        var stored = Assert.Single(await ProofFiles(api));
        Assert.Contains(stored.Key, body.GetProperty("url").GetString());
        Assert.Equal(("comprobante.png", "image/png", 600), (body.GetProperty("fileName").GetString(), body.GetProperty("contentType").GetString(), body.GetProperty("expiresInSeconds").GetInt32()));
        Assert.Equal(TimeSpan.FromSeconds(600), api.Storage.LastUrlLifetime);
        _ = order;
    }

    [Fact]
    public async Task TIE_03_the_public_tracking_never_carries_the_file_but_does_carry_the_state_and_the_reason()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;
        var stored = Assert.Single(await ProofFiles(api));
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, proofId, new { approve = false, reason = "Ilegible" })).StatusCode);

        var raw = (await Json(await Track(api, HttpMethod.Get, order.Code))).GetRawText();

        Assert.Contains("\"status\":\"Rejected\"", raw);
        Assert.Contains("Ilegible", raw);
        foreach (var forbidden in new[] { stored.Key, stored.Id.ToString(), "files.flt.example", proofId.ToString(), "payment-proofs", "comprobante.png", "X-Signature" })
            Assert.DoesNotContain(forbidden, raw);
        var proof = (await Json(await Track(api, HttpMethod.Get, order.Code))).GetProperty("proof");
        Assert.Equal(["canUpload", "status", "rejectionReason", "uploadedAt"], proof.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task TIE_03_the_panel_detail_never_carries_the_url_and_the_generic_file_route_refuses_the_proof()
    {
        var (api, order, proofId) = await Uploaded();
        using var _api = api;
        var stored = Assert.Single(await ProofFiles(api));

        var raw = (await Detail(api, order.Id)).GetRawText();
        var generic = await api.Client.SendAsync(Request(HttpMethod.Get, $"/v1/files/{stored.Id}", "Administrator"));
        var anonymous = await api.Client.GetAsync($"/v1/files/{stored.Id}");

        Assert.DoesNotContain("files.flt.example", raw);
        Assert.DoesNotContain(stored.Key, raw);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (generic.StatusCode, anonymous.StatusCode));
        Assert.Equal("ACCESO_DENEGADO", await Code(generic));
        var detail = (await Detail(api, order.Id)).GetProperty("proof");
        Assert.Equal((proofId, "PendingReview", "comprobante.png", "image/png"), (detail.GetProperty("id").GetGuid(), detail.GetProperty("status").GetString(),
            detail.GetProperty("fileName").GetString(), detail.GetProperty("contentType").GetString()));
        Assert.Empty((await Detail(api, order.Id)).GetProperty("photoUrls").EnumerateArray()); // no se mezcla con las fotos de la orden
    }

    [Fact]
    public async Task TIE_03_the_detail_has_no_proof_until_one_is_uploaded()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        var detail = await Detail(api, order.Id);

        Assert.Equal(JsonValueKind.Null, detail.GetProperty("proof").ValueKind);
    }
}
