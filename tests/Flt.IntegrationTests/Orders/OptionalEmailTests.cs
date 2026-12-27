using System.Net;
using System.Text.Json;
using Flt.Domain;
using Flt.Domain.Orders;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>REP-08, reparación: el correo es opcional, el celular es obligatorio y el cliente sin correo se une por su teléfono. Hoy es martes 10 de marzo de 2026.</summary>
public class RepairOptionalEmailTests : OrdersTestBase
{
    private static async Task<JsonElement> Place(OrdersApi api, string start, Action<Dictionary<string, object?>> change)
    {
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, start), change));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    private static Action<Dictionary<string, object?>> NoEmail(string phone = "809 555 0100", string name = "Ana Pérez")
        => b => { b["email"] = null; b["phone"] = phone; b["name"] = name; };

    [Fact]
    public async Task REP_08_a_repair_without_email_is_created_whether_the_email_is_empty_null_or_missing()
    {
        using var api = await CreateOrders();

        await Place(api, "08:00", b => b["email"] = "");
        await Place(api, "10:00", b => b["email"] = null);
        await Place(api, "12:00", b => b.Remove("email"));

        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal(("", "", "8095550100"), (customer.Email, customer.NormalizedEmail, customer.NormalizedPhone));
        Assert.Equal(3, await Query(api, db => db.Orders.CountAsync()));
    }

    [Fact]
    public async Task REP_08_a_repair_without_phone_is_rejected_even_without_email()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);

        foreach (var phone in new string?[] { null, "", "555 0100" })
        {
            var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold, b => { b["email"] = null; b["phone"] = phone; }));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["phone"], await Fields(response));
        }

        Assert.Equal((0, 0, 0, 0), await Counts(api));
    }

    [Fact]
    public async Task REP_08_no_email_is_queued_to_the_customer_but_the_technician_is_told()
    {
        using var api = await CreateOrders();

        await Place(api, "08:00", NoEmail());

        var emails = await Query(api, db => db.OutgoingEmails.ToListAsync());
        var only = Assert.Single(emails);
        Assert.Equal((EmailTemplate.NewOrder, ApiFactory.TechnicianEmail), (only.Template, only.Recipient));
    }

    [Fact]
    public async Task REP_08_the_panel_answers_without_emailing_the_customer_and_shows_no_email()
    {
        using var api = await CreateOrders();
        var order = (await Place(api, "08:00", NoEmail())).GetProperty("id").GetGuid();

        var approved = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{order}/appointment/approve", "Technician", new { }));
        var detail = await api.Client.SendAsync(Request(HttpMethod.Get, $"/v1/panel/orders/{order}", "Technician"));

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var customer = (await Json(detail)).GetProperty("customer");
        Assert.Equal(JsonValueKind.Null, customer.GetProperty("email").ValueKind);
        Assert.Equal("8095550100", customer.GetProperty("phone").GetString());
        Assert.Equal(0, await Query(api, db => db.OutgoingEmails.CountAsync(e => e.Template == EmailTemplate.AppointmentUpdated)));
    }

    [Fact]
    public async Task REP_08_the_same_phone_written_differently_is_one_customer_and_the_latest_name_wins()
    {
        using var api = await CreateOrders();

        await Place(api, "08:00", NoEmail("809-555-0100"));
        await Place(api, "10:00", NoEmail("8095550100", "Ana M. Pérez"));

        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal("Ana M. Pérez", customer.Name);
        Assert.Equal(2, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == customer.Id)));
    }

    [Fact]
    public async Task REP_08_another_phone_without_email_is_another_customer()
    {
        using var api = await CreateOrders();

        await Place(api, "08:00", NoEmail("809-555-0100"));
        await Place(api, "10:00", NoEmail("829-555-0199", "Luis Gómez"));

        Assert.Equal(2, await Query(api, db => db.Customers.CountAsync()));
    }

    [Fact]
    public async Task REP_08_an_order_with_email_and_one_without_email_and_the_same_phone_are_two_customers_and_the_first_keeps_its_email()
    {
        // Cambiada por seguridad (antes: un solo cliente): sin correo no se reutiliza a un cliente que ya tiene correo.
        using var api = await CreateOrders();

        await Place(api, "08:00", b => b["email"] = "ana@correo.com");
        await Place(api, "10:00", NoEmail("(809) 555-0100"));

        var customers = await Query(api, db => db.Customers.ToListAsync());
        Assert.Equal(2, customers.Count);
        var withEmail = customers.Single(c => c.HasEmail);
        Assert.Equal("ana@correo.com", withEmail.Email);
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == withEmail.Id)));
    }

    [Fact]
    public async Task REP_08_an_email_given_later_creates_a_new_customer_and_is_never_saved_in_the_one_found_by_phone()
    {
        // Cambiada por seguridad: un correo nunca se guarda en un cliente encontrado solo por teléfono (quien conozca un teléfono ajeno recibiría los correos del dueño).
        using var api = await CreateOrders();

        await Place(api, "08:00", NoEmail());
        await Place(api, "10:00", b => b["email"] = "Ana@Correo.com");

        var customers = await Query(api, db => db.Customers.OrderBy(c => c.Email).ToListAsync());
        Assert.Equal(2, customers.Count);
        var first = customers.Single(c => c.Email == "");
        var second = customers.Single(c => c.Email == "Ana@Correo.com");
        Assert.Equal("ana@correo.com", second.NormalizedEmail);
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == first.Id)));
        Assert.Equal(1, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == second.Id)));
        Assert.NotEmpty(await Query(api, db => db.OutgoingEmails.Where(e => e.Recipient == "Ana@Correo.com").ToListAsync()));
    }

    [Fact]
    public async Task REP_08_someone_with_another_persons_phone_and_their_own_email_does_not_receive_the_original_customers_emails_nor_change_their_name()
    {
        using var api = await CreateOrders();
        await Place(api, "08:00", NoEmail("809 555 0100", "Ana Pérez"));
        var victimOrder = await Query(api, db => db.Orders.SingleAsync());

        await Place(api, "10:00", b => { b["email"] = "atacante@correo.com"; b["phone"] = "809 555 0100"; b["name"] = "Atacante Falso"; });

        var victim = await Query(api, db => db.Customers.SingleAsync(c => c.Id == victimOrder.CustomerId));
        Assert.Equal(("Ana Pérez", ""), (victim.Name, victim.Email));
        var attackerOrder = await Query(api, db => db.Orders.SingleAsync(o => o.Id != victimOrder.Id));
        Assert.NotEqual(victim.Id, attackerOrder.CustomerId);
        // Aprobar la cita de la víctima no avisa al correo del atacante.
        var before = await Query(api, db => db.OutgoingEmails.CountAsync(e => e.Recipient == "atacante@correo.com"));
        var approved = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{victimOrder.Id}/appointment/approve", "Technician", new { }));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(before, await Query(api, db => db.OutgoingEmails.CountAsync(e => e.Recipient == "atacante@correo.com")));
    }

    [Fact]
    public async Task REP_08_an_order_without_email_and_the_phone_of_a_customer_with_email_creates_a_new_customer_and_keeps_the_name()
    {
        using var api = await CreateOrders();
        await Place(api, "08:00", b => { b["email"] = "ana@correo.com"; b["name"] = "Ana Pérez"; });

        await Place(api, "10:00", NoEmail("(809) 555-0100", "Otra Persona"));

        var customers = await Query(api, db => db.Customers.ToListAsync());
        Assert.Equal(2, customers.Count);
        Assert.Equal("Ana Pérez", customers.Single(c => c.HasEmail).Name);
        Assert.Equal("Otra Persona", customers.Single(c => !c.HasEmail).Name);
    }

    [Fact]
    public async Task REP_08_with_several_customers_of_the_same_phone_the_one_without_email_and_the_most_recent_is_chosen()
    {
        using var api = await CreateOrders();
        var older = await Seed(api, "Antiguo", "", 1);
        var newer = await Seed(api, "Reciente", "", 2);
        await Seed(api, "Con correo", "con@correo.com", 3);

        await Place(api, "10:00", NoEmail("809 555 0100", "Nuevo Nombre"));
        await Place(api, "12:00", NoEmail("809 555 0100", "Nuevo Nombre"));

        var customers = await Query(api, db => db.Customers.ToListAsync());
        Assert.Equal(3, customers.Count);
        Assert.Equal("Antiguo", customers.Single(c => c.Id == older).Name);
        Assert.Equal("Con correo", customers.Single(c => c.HasEmail).Name);
        Assert.Equal("Nuevo Nombre", customers.Single(c => c.Id == newer).Name);
    }

    private static async Task<Guid> Seed(OrdersApi api, string name, string email, int day)
    {
        var customer = Customer.Create(name, "8095550100", email);
        var when = new DateTime(2026, 1, day, 12, 0, 0, DateTimeKind.Utc);
        var order = Order.CreateEquipment(Guid.NewGuid(), 900 + day, OrderChannel.Web, customer.Id, "Calle 1", "Santo Domingo Este", null, 18.48, -69.83, null, null, null, PaymentMethod.Cash, "v1", $"seed-code-{day}", when);
        using var scope = api.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
        db.Customers.Add(customer);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    [Fact]
    public async Task REP_08_a_badly_written_email_is_rejected_and_an_empty_one_is_accepted()
    {
        using var api = await CreateOrders();
        var hold = await HoldId(api.Client);

        var bad = await PostRepair(api.Client, Body(await KocomId(api.Client), hold, b => b["email"] = "ana@"));

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(["email"], await Fields(bad));
        Assert.Equal((0, 0, 0, 0), await Counts(api));
        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(await KocomId(api.Client), hold, b => b["email"] = ""))).StatusCode);
    }

    [Fact]
    public async Task REP_08_the_same_email_still_joins_by_email_even_with_another_phone()
    {
        using var api = await CreateOrders();

        await Place(api, "08:00", b => b["email"] = "ana@correo.com");
        await Place(api, "10:00", b => { b["email"] = "ANA@correo.com"; b["phone"] = "829 555 0199"; });

        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal(("ana@correo.com", "8295550199"), (customer.NormalizedEmail, customer.Phone));
    }

    [Fact]
    public async Task REP_08_an_invoice_of_an_order_without_email_can_be_issued_and_is_not_sent()
    {
        using var api = await CreateOrders();
        var order = await Place(api, "08:00", NoEmail());
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{orderId}/appointment/approve", "Administrator", new { }))).StatusCode);

        var draft = await api.Client.SendAsync(Request(HttpMethod.Post, "/v1/panel/invoices", "Administrator", new Dictionary<string, object?>
        {
            ["orderId"] = orderId, ["lines"] = new[] { new { description = "Mano de obra", quantity = 1, unitPrice = 3000m } },
        }));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var id = (await Json(draft)).GetProperty("id").GetGuid();

        var issued = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/invoices/{id}/issue", "Administrator", new { }));
        var sent = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/invoices/{id}/send", "Administrator", new { }));

        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, sent.StatusCode);
        Assert.Equal(0, await Query(api, db => db.OutgoingEmails.CountAsync(e => e.Template == EmailTemplate.InvoiceIssued)));
    }
}

/// <summary>REP-08, compra de equipos con instalación.</summary>
public class EquipmentOptionalEmailTests : EquipmentTestBase
{
    [Fact]
    public async Task REP_08_a_purchase_without_email_is_created_and_only_the_technician_is_emailed()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 10);

        await PlaceOrder(api, [Item(intercom)], "08:00", b => b["email"] = null);
        await PlaceOrder(api, [Item(intercom)], "10:00", b => b["email"] = "");

        var emails = await Query(api, db => db.OutgoingEmails.ToListAsync());
        Assert.All(emails, e => Assert.Equal((EmailTemplate.NewOrder, ApiFactory.TechnicianEmail), (e.Template, e.Recipient)));
        Assert.Equal(2, emails.Count);
        Assert.Equal(1, await Query(api, db => db.Customers.CountAsync()));
    }

    [Fact]
    public async Task REP_08_a_purchase_without_phone_or_with_a_bad_email_is_rejected()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);

        var noPhone = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)], b => { b["email"] = null; b["phone"] = null; }));
        var badEmail = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)], b => b["email"] = "ana"));

        Assert.Equal(["phone"], await Fields(noPhone));
        Assert.Equal(["email"], await Fields(badEmail));
        Assert.Equal((0, 0, 0), await Query(api, async db => (await db.Orders.CountAsync(), await db.OrderLines.CountAsync(), await db.Appointments.CountAsync())));
    }

    [Fact]
    public async Task REP_08_repairs_and_purchases_without_email_share_the_customer_of_the_same_phone()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        var repair = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, "08:00"), b => { b["email"] = null; b["phone"] = "809-555-0100"; }));
        Assert.Equal(HttpStatusCode.Created, repair.StatusCode);

        await PlaceOrder(api, [Item(intercom)], "10:00", b => { b["email"] = null; b["phone"] = "8095550100"; b["name"] = "Ana M. Pérez"; });

        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal("Ana M. Pérez", customer.Name);
        Assert.Equal(2, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == customer.Id)));
    }
}

/// <summary>REP-08, orden de tienda de electrónicos.</summary>
public class StoreOptionalEmailTests : StoreTestBase
{
    [Fact]
    public async Task REP_08_a_store_order_without_email_is_created_and_only_the_salesperson_is_emailed()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);

        await PlaceStore(api, point, [Item(phone)], "09:00", b => b["email"] = null);
        await PlaceStore(api, point, [Item(phone)], "11:00", b => { b["email"] = ""; b["phone"] = "(809) 555-0100"; });

        Assert.Empty(await EmailRecipients(api, EmailTemplate.OrderReceived));
        Assert.Equal([ApiFactory.SalespersonEmail, ApiFactory.SalespersonEmail], await EmailRecipients(api, EmailTemplate.NewOrder));
        Assert.Equal(1, await Query(api, db => db.Customers.CountAsync()));
    }

    [Fact]
    public async Task REP_08_a_store_order_without_phone_or_with_a_bad_email_is_rejected()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);

        var noPhone = await PostStore(api.Client, StoreBody(point, [Item(phone)], change: b => { b["email"] = null; b["phone"] = ""; }));
        var badEmail = await PostStore(api.Client, StoreBody(point, [Item(phone)], change: b => b["email"] = "ana"));

        Assert.Equal(["phone"], await Fields(noPhone));
        Assert.Equal(["email"], await Fields(badEmail));
        Assert.Equal((0, 0, 0), await StoreCounts(api));
    }

    [Fact]
    public async Task REP_08_the_release_of_an_unclaimed_order_without_email_cancels_it_and_sends_nothing_to_the_customer()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        var placed = await PlaceStore(api, point, [Item(phone)], "10:00", b => b["email"] = null);
        SetNow(api, PickupUtc.AddHours(48));

        var released = await RunRelease(api);

        Assert.Equal(1, released);
        Assert.Equal(OrderStatus.Cancelled, (await OrderOf(api, placed.Id)).Status);
        Assert.Empty(await EmailRecipients(api, EmailTemplate.StoreOrderReleased));
    }
}
