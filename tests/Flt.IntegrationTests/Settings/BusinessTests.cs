using System.Net;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Settings;

/// <summary>Datos del negocio y cuentas bancarias: solo el administrador.</summary>
public class BusinessTests : SettingsTestBase
{
    [Fact]
    public async Task The_profile_starts_with_only_the_name_and_invents_nothing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var profile = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/business"));

        Assert.Equal("FLT Technologies", profile.GetProperty("name").GetString());
        foreach (var field in new[] { "email", "phone", "whatsApp", "invoiceAddress" })
            Assert.Equal(System.Text.Json.JsonValueKind.Null, profile.GetProperty(field).ValueKind);
    }

    [Fact]
    public async Task Saving_the_profile_keeps_it_and_trims_the_values()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, "/v1/panel/business",
            new { name = " FLT Technologies ", email = " ventas@flt.example ", phone = "809-555-0100", whatsApp = "", invoiceAddress = "Calle 1, Santo Domingo Este" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var read = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/business"));
        Assert.Equal("ventas@flt.example", read.GetProperty("email").GetString());
        Assert.Equal("809-555-0100", read.GetProperty("phone").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("whatsApp").ValueKind);
        Assert.Equal("Calle 1, Santo Domingo Este", read.GetProperty("invoiceAddress").GetString());
    }

    [Fact]
    public async Task A_wrong_email_or_an_empty_name_is_rejected_naming_the_fields_and_nothing_changes()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, "/v1/panel/business", new { name = "  ", email = "no-es-correo" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("NEGOCIO_INVALIDO", await Code(response));
        Assert.Equal(["name", "email"], await Fields(response));
        Assert.Equal("FLT Technologies", (await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/business"))).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Profile_changes_are_in_the_history_field_by_field()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        await AsAdmin(client, HttpMethod.Put, "/v1/panel/business", new { name = "FLT Technologies", phone = "809-555-0100" });

        var entry = Assert.Single(await Read(factory, db => db.AuditEntries.Where(e => e.EntityType == "BusinessProfile").ToListAsync()));
        Assert.Equal("Updated.Phone", entry.Action);
        Assert.Null(entry.OldValue);
        Assert.Equal("809-555-0100", entry.NewValue);
        Assert.Equal(AdminId, entry.UserId);
    }

    [Fact]
    public async Task A_bank_account_is_created_listed_and_removed_by_turning_it_off()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var created = await AsAdmin(client, HttpMethod.Post, "/v1/panel/bank-accounts", new { bank = " Banco Popular ", number = "123456789", holder = "FLT Technologies SRL" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = await Json(created);
        Assert.Equal("Banco Popular", account.GetProperty("bank").GetString());
        Assert.True(account.GetProperty("isActive").GetBoolean());

        var id = account.GetProperty("id").GetGuid();
        var off = await AsAdmin(client, HttpMethod.Put, $"/v1/panel/bank-accounts/{id}", new { bank = "Banco Popular", number = "123456789", holder = "FLT Technologies SRL", isActive = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var list = (await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/bank-accounts"))).EnumerateArray().ToList();
        var listed = Assert.Single(list);
        Assert.False(listed.GetProperty("isActive").GetBoolean());
        Assert.Equal(1, await Read(factory, db => db.BankAccounts.CountAsync())); // no se borra
    }

    [Fact]
    public async Task A_bank_account_missing_a_field_is_rejected_naming_it()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Post, "/v1/panel/bank-accounts", new { bank = "Banco Popular", number = "", holder = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CUENTA_INVALIDA", await Code(response));
        Assert.Equal(["number", "holder"], await Fields(response));
        Assert.Equal(0, await Read(factory, db => db.BankAccounts.CountAsync()));
    }

    [Fact]
    public async Task An_unknown_bank_account_is_a_404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, $"/v1/panel/bank-accounts/{Guid.NewGuid()}", new { bank = "B", number = "1", holder = "T", isActive = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("CUENTA_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task Bank_account_changes_are_in_the_history()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var account = await Json(await AsAdmin(client, HttpMethod.Post, "/v1/panel/bank-accounts", new { bank = "Banco Popular", number = "123", holder = "FLT" }));
        var id = account.GetProperty("id").GetGuid();

        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/bank-accounts/{id}", new { bank = "Banco Popular", number = "456", holder = "FLT", isActive = true });

        var actions = (await Read(factory, db => db.AuditEntries.Where(e => e.EntityType == "BankAccount").OrderBy(e => e.Action).ToListAsync())).Select(e => e.Action);
        Assert.Equal(["Created", "Updated.Number"], actions);
    }

    [Fact]
    public async Task Only_the_administrator_reaches_the_business_data_and_the_accounts()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        string[] urls = ["/v1/panel/business", "/v1/panel/bank-accounts"];

        foreach (var url in urls)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, url))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Get, url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Get, url, "Salesperson", Guid.NewGuid()))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await AsAdmin(client, HttpMethod.Get, url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Put, "/v1/panel/business", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, HttpMethod.Post, "/v1/panel/bank-accounts", new { bank = "B", number = "1", holder = "T" })).StatusCode);
    }
}
