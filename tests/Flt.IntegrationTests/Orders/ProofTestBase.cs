using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Flt.Domain.Orders;
using Flt.Domain.Files;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Flt.IntegrationTests.Orders;

/// <summary>Lo común de las pruebas de comprobantes y entrega (026). Mismo reloj y mismos puntos que la orden de tienda (025).</summary>
public abstract class ProofTestBase : StoreTestBase
{
    protected static byte[] Png(int width = 24, int height = 24)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(10, 120, 200));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    protected static byte[] Jpeg()
    {
        using var bitmap = new SKBitmap(24, 24);
        bitmap.Erase(new SKColor(200, 30, 30));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>Un PDF mínimo y válido de <paramref name="size"/> bytes (con relleno de comentarios antes del final).</summary>
    protected static byte[] Pdf(int size = 0)
    {
        var head = "%PDF-1.4\n1 0 obj<</Type/Catalog>>endobj\n";
        var tail = "trailer<</Root 1 0 R>>\n%%EOF\n";
        var padding = Math.Max(0, size - head.Length - tail.Length);
        return Encoding.ASCII.GetBytes(head + new string('%', padding) + tail);
    }

    protected static byte[] Executable() => [.. "MZ"u8.ToArray(), .. new byte[] { 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 }, .. Encoding.ASCII.GetBytes("This program cannot be run in DOS mode.")];

    protected static byte[] Text() => Encoding.UTF8.GetBytes("Esto es solo un texto que dice ser un comprobante.");

    protected static Task<HttpResponseMessage> UploadProof(OrdersApi api, string code, byte[]? content, string fileName = "comprobante.png", string contentType = "image/png")
    {
        var form = new MultipartFormDataContent { { new StringContent("x"), "otro" } };
        if (content is not null)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            form.Add(part, "file", fileName);
        }

        return api.Client.PostAsync($"/v1/tracking/{code}/proof", form);
    }

    protected static async Task<JsonElement> UploadOk(OrdersApi api, string code, byte[]? content = null, string fileName = "comprobante.png", string contentType = "image/png")
    {
        var response = await UploadProof(api, code, content ?? Png(), fileName, contentType);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    protected static Task<HttpResponseMessage> Verify(OrdersApi api, Guid proofId, object? body, string? role = "Salesperson")
        => api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/payment-proofs/{proofId}/verify", role, body ?? new { }));

    protected static Task<HttpResponseMessage> ProofFile(OrdersApi api, Guid proofId, string? role = "Salesperson")
        => api.Client.SendAsync(Request(HttpMethod.Get, $"/v1/panel/payment-proofs/{proofId}/file", role));

    protected static Task<HttpResponseMessage> Deliver(OrdersApi api, Guid orderId, object? body = null, string? role = "Salesperson")
        => api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{orderId}/deliver", role, body ?? new { }));

    protected static Task<PaymentProof[]> ProofsOf(OrdersApi api, Guid orderId)
        => Query(api, async db => (await db.PaymentProofs.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync()).OrderBy(p => p.UploadedAtUtc).ToArray());

    protected static async Task<Guid> ProofIdOf(OrdersApi api, Guid orderId, string role = "Administrator")
        => (await Detail(api, orderId, role)).GetProperty("proof").GetProperty("id").GetGuid();

    protected static Task<Payment[]> PaymentsOf(OrdersApi api, Guid orderId)
        => Query(api, async db => await db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToArrayAsync());

    protected static Task<StoredFile[]> ProofFiles(OrdersApi api)
        => Query(api, async db => await db.Files.AsNoTracking().Where(f => f.Purpose == FilePurpose.PaymentProof).ToArrayAsync());

    /// <summary>Una orden de tienda pagada por transferencia (con una cuenta activa), lista para subir el comprobante.</summary>
    protected static async Task<(OrdersApi Api, Guid Phone, Placed Order)> TransferOrder(int quantity = 2)
    {
        var api = await CreateStore();
        await NewAccount(api);
        var phone = await NewElectronic(api, "Teléfono de prueba", 18500m, 5);
        var point = await NewPoint(api, 2, name: "Punto Norte");
        var order = await PlaceStore(api, point, [Item(phone, quantity)], change: b => b["paymentMethod"] = "Transfer");
        return (api, phone, order);
    }

    /// <summary>Una orden de tienda para pagar en efectivo al recoger.</summary>
    protected static async Task<(OrdersApi Api, Guid Phone, Placed Order)> CashOrder(int quantity = 2)
    {
        var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", 18500m, 5);
        var point = await NewPoint(api, 2, name: "Punto Norte");
        var order = await PlaceStore(api, point, [Item(phone, quantity)]);
        return (api, phone, order);
    }

}
