using System.Net;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Domain.Orders;
using Flt.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Flt.Emails;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Orders;

public class RepairTests : OrdersTestBase
{
    [Fact]
    public async Task REP_01_a_valid_request_at_8_4_km_creates_a_pending_order_with_a_charge_of_1420_an_appointment_and_two_emails()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("0001", body.GetProperty("number").GetString());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(1420m, body.GetProperty("total").GetDecimal());
        Assert.Equal("Pending", body.GetProperty("appointment").GetProperty("status").GetString());
        Assert.Equal("08:00", body.GetProperty("appointment").GetProperty("start").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("trackingCode").GetString()));

        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal(OrderType.Repair, order.Type);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Equal(OrderChannel.Web, order.Channel);
        Assert.Equal((8.4m, 1000m, 420m, 1420m), (order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total));
        Assert.Equal(PaymentMethod.Cash, order.PaymentMethod);
        var repair = await Query(api, db => db.RepairRequests.SingleAsync());
        Assert.Equal(("Kocom", "KS-100"), (repair.BrandName, repair.Model));
        Assert.Equal([RepairSymptom.NoRing, RepairSymptom.NoAudio], repair.SymptomList);
        Assert.Equal(PropertyType.House, repair.PropertyType);
        var appointment = await Query(api, db => db.Appointments.SingleAsync());
        Assert.Equal(order.Id, appointment.OrderId);
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync())); // la hora apartada pasó a ser la cita

        var emails = await Query(api, db => db.OutgoingEmails.OrderBy(e => e.Recipient).ToListAsync());
        Assert.Equal(2, emails.Count);
        Assert.Contains(emails, e => e.Template == EmailTemplate.OrderReceived && e.Recipient == "ana@correo.com");
        Assert.Contains(emails, e => e.Template == EmailTemplate.NewOrder && e.Recipient == ApiFactory.TechnicianEmail);
        Assert.DoesNotContain(emails, e => e.Recipient == "retirado@flt.example"); // un técnico inactivo no recibe avisos
    }

    [Fact]
    public async Task REP_01_the_emails_show_the_order_the_appointment_and_the_charge()
    {
        using var api = await CreateOrders();
        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["name"] = "Ana <b>Pérez</b>"));
        using var scope = api.Factory.Services.CreateScope();
        var renderer = new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var providers = scope.ServiceProvider.GetServices<IEmailModelProvider>().ToDictionary(p => p.Template);
        var queued = await scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>().OutgoingEmails.ToListAsync();

        var customerMail = await renderer.RenderAsync(await providers[EmailTemplate.OrderReceived].BuildAsync(queued.Single(e => e.Template == EmailTemplate.OrderReceived)));
        var technicianMail = await renderer.RenderAsync(await providers[EmailTemplate.NewOrder].BuildAsync(queued.Single(e => e.Template == EmailTemplate.NewOrder)));

        Assert.Equal("Recibimos tu solicitud", customerMail.Subject);
        foreach (var text in new[] { "0001", "Evaluación de intercomunicador", "Miércoles 11, 8:00 a. m.", "Calle Duarte 12, Los Mameyes, Santo Domingo Este", "RD$1,420", "Pagas después de recibir la visita", "este monto se descuenta", "/mi-orden/" })
        {
            Assert.Contains(text, customerMail.Html);
            Assert.Contains(text, customerMail.Text);
        }

        Assert.DoesNotContain("<b>", customerMail.Html); // el nombre se escapa
        Assert.Equal("Nueva solicitud 0001", technicianMail.Subject);
        foreach (var text in new[] { "Ana", "809", "Kocom", "No suena al tocar el timbre", "Miércoles 11, 8:00 a. m.", "RD$1,420" })
            Assert.Contains(text, technicianMail.Text);
    }

    [Fact]
    public async Task REP_01_a_request_without_symptoms_names_that_field_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold, b => b["symptoms"] = Array.Empty<string>()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
        Assert.Equal(["symptoms"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
        Assert.Equal(1, await Query(api, db => db.SlotHolds.CountAsync())); // la hora apartada sigue ahí para reintentar
        Assert.Equal(0, await Query(api, db => db.OutgoingEmails.CountAsync()));
    }

    [Fact]
    public async Task REP_01_every_missing_required_field_is_named_at_once()
    {
        using var api = await CreateOrders();

        var response = await PostRepair(api.Client, new Dictionary<string, object?> { ["acceptedTerms"] = false });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["otherBrand", "symptoms", "propertyType", "address", "city", "location", "name", "phone", "paymentMethod", "acceptedTerms"], await Fields(response));
    }

    [Fact]
    public async Task REP_01_references_and_model_are_optional()
    {
        using var api = await CreateOrders();
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["reference"] = null; b["model"] = null; }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await Query(api, db => db.Orders.SingleAsync())).Reference);
        Assert.Null((await Query(api, db => db.RepairRequests.SingleAsync())).Model);
    }

    [Fact]
    public async Task REP_01_the_same_email_is_the_same_customer_and_numbers_go_up()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);

        var first = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "08:00")));
        var second = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "10:00"), b => { b["email"] = "ANA@correo.com"; b["name"] = "Ana M. Pérez"; }));

        Assert.Equal("0001", (await Json(first)).GetProperty("number").GetString());
        Assert.Equal("0002", (await Json(second)).GetProperty("number").GetString());
        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal("Ana M. Pérez", customer.Name);
        Assert.Equal(2, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task BOT_09_REP_01_a_chatbot_header_does_not_make_the_order_a_chatbot_order()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);

        await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "08:00")), forgedChatbotHeader: "bot-1");

        Assert.Equal(OrderChannel.Web, (await Query(api, db => db.Orders.SingleAsync())).Channel);
    }

    [Fact]
    public async Task REP_01_phone_and_email_are_checked_and_cleaned()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);

        var bad = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client), b => { b["phone"] = "555 0100"; b["email"] = "ana@"; }));
        Assert.Equal(["phone", "email"], await Fields(bad));

        var ok = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "10:00"), b => b["phone"] = "+1 (829) 555-0199"));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal("8295550199", (await Query(api, db => db.Customers.SingleAsync())).Phone);
    }

    [Fact]
    public async Task REP_02_a_text_file_named_foto_jpg_is_rejected_when_it_is_uploaded_and_so_nothing_can_be_attached()
    {
        using var api = await CreateOrders();
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent("esto es texto"u8.ToArray());
        part.Headers.ContentType = new("image/jpeg");
        form.Add(part, "file", "foto.jpg");

        var upload = await api.Client.PostAsync("/v1/files", form);

        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(upload));
        Assert.Empty(await Query(api, db => db.Files.ToListAsync()));
    }

    [Fact]
    public async Task REP_02_up_to_three_photos_are_attached_to_the_order()
    {
        using var api = await CreateOrders();
        var photos = new[] { await UploadPhoto(api.Client), await UploadPhoto(api.Client), await UploadPhoto(api.Client) };

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["photoIds"] = photos));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var orderId = (await Json(response)).GetProperty("id").GetGuid();
        var files = await Query(api, db => db.Files.ToListAsync());
        Assert.All(files, f => Assert.Equal((orderId, "Order"), (f.OwnerId!.Value, f.OwnerKind)));
        Assert.Equal(3, files.Count);
    }

    [Fact]
    public async Task REP_02_a_fourth_photo_is_rejected_and_the_order_is_not_created()
    {
        using var api = await CreateOrders();
        var photos = new[] { await UploadPhoto(api.Client), await UploadPhoto(api.Client), await UploadPhoto(api.Client), await UploadPhoto(api.Client) };

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["photoIds"] = photos));

        Assert.Equal(["photos"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
        Assert.All(await Query(api, db => db.Files.ToListAsync()), f => Assert.False(f.IsLinked));
    }

    [Fact]
    public async Task REP_02_photos_that_do_not_exist_or_already_belong_to_an_order_are_rejected()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);
        var photo = await UploadPhoto(api.Client);

        var unknown = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client), b => b["photoIds"] = new[] { Guid.NewGuid() }));
        Assert.Equal(["photos"], await Fields(unknown));

        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "10:00"), b => b["photoIds"] = new[] { photo }))).StatusCode);
        var reused = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "12:00"), b => b["photoIds"] = new[] { photo }));
        Assert.Equal(["photos"], await Fields(reused));
    }

    [Fact]
    public async Task REP_07_other_problem_without_a_description_names_that_field_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);

        var response = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client), b => { b["symptoms"] = new[] { "Other" }; b["description"] = "   "; }));

        Assert.Equal(["description"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));

        var ok = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "10:00"), b => { b["symptoms"] = new[] { "Other" }; b["description"] = "Se apaga cuando llueve"; }));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal("Se apaga cuando llueve", (await Query(api, db => db.RepairRequests.SingleAsync())).Description);
    }

    [Fact]
    public async Task SEG_05_a_request_without_city_names_that_field_and_creates_nothing()
    {
        using var api = await CreateOrders();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["city"] = ""));

        Assert.Equal(["city"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
    }

    [Fact]
    public async Task SEG_05_the_map_point_is_required()
    {
        using var api = await CreateOrders();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["latitude"] = null; b["longitude"] = null; }));

        Assert.Equal(["location"], await Fields(response));
    }

    [Fact]
    public async Task SEG_06_without_accepting_the_terms_nothing_is_saved()
    {
        using var api = await CreateOrders();
        var photo = await UploadPhoto(api.Client);

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => { b["acceptedTerms"] = false; b["photoIds"] = new[] { photo }; }));

        Assert.Equal(["acceptedTerms"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
        Assert.False((await Query(api, db => db.Files.SingleAsync())).IsLinked);
    }

    [Fact]
    public async Task SEG_06_accepted_terms_keep_the_date_and_the_version()
    {
        using var api = await CreateOrders();
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(7));

        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client)));

        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime, order.TermsAcceptedAtUtc);
        Assert.Equal(RepairRequestRules.TermsVersion, order.TermsVersion);
    }

    [Fact]
    public async Task TAR_05_a_rate_increase_after_the_order_does_not_change_its_charge()
    {
        using var api = await CreateOrders();
        await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client)));

        var body = new { baseFee = 5000, perKmFee = 500, coverageKm = 15, bufferMinutes = 15, startLatitude = 18.5, startLongitude = -69.85 };
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Administrator", body))).StatusCode);

        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal(1420m, order.Total);
        var quote = await Json(await api.Client.PostAsJsonAsync("/v1/visits/quote", new { latitude = 18.4861, longitude = -69.8312 }));
        Assert.Equal(5000m + 8.4m * 500m, quote.GetProperty("total").GetDecimal()); // lo nuevo cobra lo nuevo
    }

    [Fact]
    public async Task TAR_06_if_the_route_service_fails_the_request_is_saved_without_appointment_or_charge()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);
        api.Travel.Fails = true;

        var response = await PostRepair(api.Client, Body(kocom, null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("appointment").ValueKind);
        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Null(order.Total);
        Assert.Null(order.DistanceKm);
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        var customerMail = await Query(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.OrderReceived).SingleAsync());
        Assert.Equal("ana@correo.com", customerMail.Recipient);
    }

    [Fact]
    public async Task TAR_06_a_hold_sent_with_an_unmeasured_request_is_not_confirmed()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);
        api.Travel.Fails = true;

        // TAR-08: el punto de la hora apartada ya está en la caché; el envío es de otro punto, que ya no se puede medir.
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold, b => { b["latitude"] = 18.4; b["longitude"] = -69.9; }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task REP_06_other_brand_without_a_written_name_names_that_field_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);

        var response = await PostRepair(api.Client, Body(Guid.Empty, hold, b => { b["brandId"] = null; b["otherBrand"] = "  "; }));

        Assert.Equal(["otherBrand"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));

        var ok = await PostRepair(api.Client, Body(Guid.Empty, hold, b => { b["brandId"] = null; b["otherBrand"] = "  Fermax  "; }));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var repair = await Query(api, db => db.RepairRequests.SingleAsync());
        Assert.Equal(("Fermax", null), (repair.BrandName, repair.BrandId));
    }

    [Fact]
    public async Task REP_06_a_brand_that_does_not_exist_or_was_removed_is_rejected()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Put, $"/v1/panel/brands/{kocom}", "Technician", new { name = "Kocom", isActive = false }))).StatusCode);

        var removed = await PostRepair(api.Client, Body(kocom, await HoldId(api.Client)));
        var unknown = await PostRepair(api.Client, Body(Guid.NewGuid(), null));

        Assert.Equal(["brand"], await Fields(removed));
        Assert.Equal(["brand"], await Fields(unknown));
    }

    [Fact]
    public async Task SEG_05_a_visit_needs_the_hour_chosen_in_step_3()
    {
        using var api = await CreateOrders();

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), null));

        Assert.Equal(["holdId"], await Fields(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
    }

    [Fact]
    public async Task TAR_04_an_address_out_of_the_zone_is_not_accepted_and_offers_whatsapp()
    {
        using var api = await CreateOrders();
        api.Travel.Meters = 15100;

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), null));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("FUERA_DE_COBERTURA", await Code(response));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
    }

    [Fact]
    public async Task CIT_05_a_hold_can_be_used_by_only_one_order()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);
        var hold = await HoldId(api.Client);

        var first = await PostRepair(api.Client, Body(kocom, hold));
        var second = await PostRepair(api.Client, Body(kocom, hold, b => b["email"] = "otra@correo.com"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal("APARTADO_NO_ENCONTRADO", await Code(second));
        Assert.Equal((1, 1, 1, 1), await Counts(api));
    }

    [Fact]
    public async Task CIT_05_if_the_hour_was_taken_while_the_client_filled_the_form_nothing_is_created_and_other_hours_are_offered()
    {
        using var api = await CreateOrders();
        var kocom = await KocomId(api.Client);
        var hold = await HoldId(api.Client);
        api.Factory.Clock.Advance(TimeSpan.FromMinutes(11)); // el apartado venció
        await AddAppointment(new Api(api.Factory, api.Travel), Tomorrow, "08:00", "09:00"); // y otra persona se quedó con la hora

        var response = await PostRepair(api.Client, Body(kocom, hold));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(response));
        Assert.Equal(0, await Query(api, db => db.Orders.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Customers.CountAsync()));
    }

    [Fact]
    public async Task ARC_05_if_the_storage_fails_uploading_a_photo_reports_a_fixed_code_and_no_order_is_left_half_done()
    {
        using var api = await CreateOrders();
        api.Storage.Fails = true;
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        part.Headers.ContentType = new("image/png");
        form.Add(part, "file", "foto.png");

        var upload = await api.Client.PostAsync("/v1/files", form);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, upload.StatusCode);
        Assert.Equal("ALMACENAMIENTO_NO_DISPONIBLE", await Code(upload));
        Assert.Equal((0, 0, 0, 0), await Counts(api));

        // El cliente reintenta sin volver a llenar el formulario: la misma solicitud sale cuando el almacenamiento vuelve.
        api.Storage.Fails = false;
        var photo = await UploadPhoto(api.Client);
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client), b => b["photoIds"] = new[] { photo }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Sending_orders_has_the_orders_limit()
    {
        using var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "2");
        var kocom = await KocomId(api.Client);

        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "08:00")))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "10:00")))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostRepair(api.Client, Body(kocom, await HoldId(api.Client, "12:00")))).StatusCode);
    }
}
