using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Flt.Domain.Drafts;
using Flt.Domain.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>BOR-01, BOR-02, BOR-03, BOR-07, BOR-08 y BOR-11: el chatbot prepara borradores sin datos personales ni reglas propias.</summary>
public class DraftCreationTests : DraftTestBase
{
    [Fact]
    public async Task BOR_01_a_repair_draft_returns_a_private_link_and_a_24_hour_expiration_and_is_not_an_order()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);

        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand), key);

        Assert.Equal("Repair", draft.Body.GetProperty("type").GetString());
        Assert.Equal(api.Factory.Clock.UtcNow.UtcDateTime.AddHours(24), draft.Body.GetProperty("expiresAt").GetDateTime().ToUniversalTime());
        Assert.Matches("^[A-Za-z0-9_-]{43}$", draft.Code); // 256 bits
        Assert.Equal((0, 0, 0, 0), await Counts(api)); // ni orden, ni cliente, ni solicitud, ni cita
        var stored = await DraftOf(api, draft.Id);
        Assert.Equal((DraftType.Repair, DraftStatus.Open), (stored.Type, stored.Status));
    }

    [Fact]
    public async Task BOR_01_an_installation_draft_does_not_hold_any_time_nor_take_stock_nor_show_in_the_panel_orders()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 5);

        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)]), key);

        Assert.Equal("Installation", draft.Body.GetProperty("type").GetString());
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        var orders = await AsAdministrator(api, HttpMethod.Get, "/v1/panel/orders");
        Assert.Equal(0, (await Json(orders)).GetArrayLength());
    }

    [Fact]
    public async Task BOR_01_an_electronics_draft_does_not_reserve_the_pickup_hour_nor_take_stock()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 3);

        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone, 2)]), key);

        Assert.Equal("Electronics", draft.Body.GetProperty("type").GetString());
        Assert.Equal(3, await StockOf(api, phone));
        Assert.Empty(await BookingsOf(api));
        Assert.Equal(0, (await Json(await AsAdministrator(api, HttpMethod.Get, "/v1/panel/orders"))).GetArrayLength());
    }

    [Fact]
    public async Task BOR_06_only_the_hash_of_the_code_is_stored_and_it_matches_the_link()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);

        var stored = await DraftOf(api, draft.Id);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(draft.Code))), stored.TokenHash);
        Assert.DoesNotContain(draft.Code, stored.ContentJson);
        Assert.DoesNotContain(draft.Code, stored.IdempotencyKey);
        var anywhere = await Query(api, db => db.OrderDrafts.CountAsync(d => d.TokenHash == draft.Code || d.ContentJson.Contains(draft.Code)));
        Assert.Equal(0, anywhere);
    }

    [Theory]
    [InlineData("name", "Ana Pérez")]
    [InlineData("phone", "809 555 0100")]
    [InlineData("email", "ana@correo.com")]
    [InlineData("address", "Calle Duarte 12")]
    [InlineData("customerName", "Ana")]
    [InlineData("whatsapp", "8095550100")]
    public async Task BOR_01_any_personal_field_is_rejected_with_its_name_and_nothing_is_saved(string field, string value)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b[field] = value), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BORRADOR_DATOS_PERSONALES", await Code(response));
        Assert.Contains(field, await Fields(response));
        Assert.Equal(0, await DraftCount(api));
    }

    [Theory]
    [InlineData("price")]
    [InlineData("discount")]
    [InlineData("status")]
    [InlineData("appointment")]
    [InlineData("total")]
    [InlineData("holdId")]
    public async Task BOR_02_a_price_discount_status_or_appointment_is_rejected_by_name_because_the_server_calculates_them(string field)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b[field] = 1), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BORRADOR_CAMPO_NO_PERMITIDO", await Code(response));
        Assert.Contains(field, await Fields(response));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_01_a_phone_or_an_email_written_inside_the_description_is_rejected_too()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);

        var phone = await PostDraft(api, "repair", RepairDraftBody(brand, change: b => b["description"] = "Llámenme al 809 555 0100 por favor"), key);
        var mail = await PostDraft(api, "repair", RepairDraftBody(brand, "otro", b => b["description"] = "escribir a ana@correo.com"), key);

        Assert.Equal("BORRADOR_DATOS_PERSONALES", await Code(phone));
        Assert.Equal("BORRADOR_DATOS_PERSONALES", await Code(mail));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_01_without_a_key_with_a_wrong_key_with_a_revoked_key_or_with_a_panel_session_the_answer_is_401()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var body = InstallationDraftBody([Item(intercom)]);
        var keyId = await Query(api, db => db.ApiKeys.Select(k => k.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/api-keys/{keyId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostDraft(api, "installation", body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostDraft(api, "installation", body, "flt_bot_inventada")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostDraft(api, "installation", body, key)).StatusCode); // anulada

        var web = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/drafts/installation") { Content = JsonContent.Create(body) };
        web.Headers.Add("X-Test-Role", "Administrator");
        web.Headers.Add("X-Conversation-Id", Conversation);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.SendAsync(web)).StatusCode);
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_01_writing_a_draft_needs_a_valid_conversation_id()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key, conversation: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CONVERSACION_REQUERIDA", await Code(response));
    }

    [Fact]
    public async Task BOR_02_an_inactive_spare_unknown_or_electronic_product_is_rejected_in_an_installation()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var inactive = await NewProduct(api, "Inactivo", active: false);
        var spare = await NewProduct(api, "Repuesto", category: "SparePart");
        var electronic = await NewElectronic(api);

        foreach (var (id, i) in new[] { inactive, spare, electronic, Guid.NewGuid() }.Select((id, i) => (id, i)))
        {
            var response = await PostDraft(api, "installation", InstallationDraftBody([Item(id)], $"k-{i}"), key);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
            Assert.Contains("items", await Fields(response));
            Assert.False(string.IsNullOrWhiteSpace((await Json(response)).GetProperty("message").GetString()));
        }

        Assert.Equal(0, await DraftCount(api));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(100000)]
    public async Task BOR_02_a_quantity_outside_1_to_10_is_rejected(int quantity)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom, quantity)]), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("items", await Fields(response));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_02_a_product_without_stock_is_rejected_with_the_fixed_code_and_how_many_are_left()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 1);
        var point = await NewPoint(api);
        var phone = await NewElectronic(api, stock: 0);

        var install = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)]), key);
        var store = await PostDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], "e1"), key);

        Assert.Equal(HttpStatusCode.BadRequest, install.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(install));
        Assert.Equal(1, (await Json(install)).GetProperty("data").GetProperty("lines")[0].GetProperty("available").GetInt32());
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(store));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_02_an_installation_product_without_installation_minutes_is_rejected_with_its_own_code()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var noInstall = await NewProduct(api, "Sin instalación", installMinutes: 0);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(noInstall)]), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PRODUCTO_SIN_INSTALACION", await Code(response));
    }

    [Fact]
    public async Task BOR_02_an_electronics_draft_needs_an_active_pickup_point_and_an_electronic_product()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var point = await NewPoint(api);
        var closed = await NewPoint(api, name: "Cerrado", active: false);
        var phone = await NewElectronic(api);
        var intercom = await NewProduct(api);

        Assert.Contains("pickupPointId", await Fields(await PostDraft(api, "electronics", new { idempotencyKey = "a", items = new[] { Item(phone) } }, key)));
        Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(await PostDraft(api, "electronics", ElectronicsDraftBody(Guid.NewGuid(), [Item(phone)], "b"), key)));
        Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(await PostDraft(api, "electronics", ElectronicsDraftBody(closed, [Item(phone)], "c"), key)));
        Assert.Equal("SOLICITUD_INVALIDA", await Code(await PostDraft(api, "electronics", ElectronicsDraftBody(point, [Item(intercom)], "d"), key)));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_02_repair_symptoms_brand_model_and_description_follow_the_rules_of_the_web()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);

        async Task<string[]> Bad(string idempotency, Action<Dictionary<string, object?>> change)
        {
            var response = await PostDraft(api, "repair", RepairDraftBody(brand, idempotency, change), key);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
            return await Fields(response);
        }

        Assert.Contains("symptoms", await Bad("a", b => b["symptoms"] = Array.Empty<string>()));
        Assert.Contains("symptoms", await Bad("b", b => b["symptoms"] = new[] { "Inventado" }));
        Assert.Contains("description", await Bad("c", b => b["description"] = new string('x', 1001))); // el límite de la web: 1000
        Assert.Contains("description", await Bad("d", b => { b["symptoms"] = new[] { "Other" }; b["description"] = ""; }));
        Assert.Contains("model", await Bad("e", b => b["model"] = new string('m', 81)));
        Assert.Contains("brandId", await Bad("f", b => b["brandId"] = Guid.NewGuid()));
        Assert.Contains("otherBrand", await Bad("g", b => { b["brandId"] = null; b["otherBrand"] = ""; }));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_02_a_repair_draft_with_another_brand_by_name_and_the_description_at_the_limit_is_accepted()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        var draft = await CreateDraft(api, "repair", RepairDraftBody(Guid.Empty, change: b =>
        {
            b["brandId"] = null;
            b["otherBrand"] = "Marca Rara";
            b["description"] = new string('x', 1000);
        }), key);

        var stored = await DraftOf(api, draft.Id);
        Assert.Contains("Marca Rara", stored.ContentJson);
    }

    [Fact]
    public async Task BOR_01_a_conversation_id_that_is_a_phone_number_is_never_stored_or_shown_and_still_groups_drafts_and_photos()
    {
        const string phone = "8095550123"; // n8n podría armar la conversación con el teléfono del cliente
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photo = await UploadBotPhoto(api, key, phone);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand, "p1", b => b["fileIds"] = new[] { photo }), key, phone); // la foto es de esa conversación

        var stored = await DraftOf(api, draft.Id);
        var file = await Query(api, db => db.Files.AsNoTracking().SingleAsync(f => f.Id == photo));
        Assert.DoesNotContain(phone, stored.ConversationId);
        Assert.DoesNotContain(phone, file.UploadConversationId);

        var panel = await (await AsAdministrator(api, HttpMethod.Get, "/v1/panel/drafts")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(phone, panel);

        // La misma conversación sigue sumando para el máximo de abiertos y otra no.
        Assert.Equal(HttpStatusCode.Created, (await PostDraft(api, "repair", RepairDraftBody(brand, "p2"), key, phone)).StatusCode);
        Assert.Equal(2, await Query(api, db => db.OrderDrafts.CountAsync(d => d.ConversationId == stored.ConversationId)));
        Assert.Equal(HttpStatusCode.Created, (await PostDraft(api, "repair", RepairDraftBody(brand, "p3"), key, "8095550124")).StatusCode);
        Assert.Equal(2, await Query(api, db => db.OrderDrafts.CountAsync(d => d.ConversationId == stored.ConversationId)));
    }

    [Fact]
    public async Task BOR_02_photos_that_are_not_the_chatbots_or_not_from_this_conversation_or_already_used_are_rejected()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var webPhoto = await UploadPhoto(api.Client); // la subió un visitante de la web
        var otherConversation = await UploadBotPhoto(api, key, "otra-conversacion");
        var mine = await UploadBotPhoto(api, key);

        async Task<HttpResponseMessage> With(string idempotency, params Guid[] ids)
            => await PostDraft(api, "repair", RepairDraftBody(brand, idempotency, b => b["fileIds"] = ids), key);

        foreach (var (ids, i) in new[] { new[] { webPhoto }, [otherConversation], [Guid.NewGuid()], [mine, webPhoto] }.Select((ids, i) => (ids, i)))
        {
            var response = await With($"bad-{i}", ids);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("BORRADOR_FOTOS_INVALIDAS", await Code(response));
            Assert.False(string.IsNullOrWhiteSpace((await Json(response)).GetProperty("message").GetString()));
        }

        Assert.Equal(0, await DraftCount(api));
        var ok = await With("ok", mine);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

        // La misma foto no sirve para un segundo borrador.
        var again = await With("again", mine);
        Assert.Equal("BORRADOR_FOTOS_INVALIDAS", await Code(again));
    }

    [Fact]
    public async Task BOR_02_more_than_three_photos_are_rejected()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photos = new List<Guid>();
        for (var i = 0; i < 3; i++) photos.Add(await UploadBotPhoto(api, key)); // el cuarto archivo ya no se puede subir (tope de 3 sin reclamar)
        photos.Add(Guid.NewGuid());

        var response = await PostDraft(api, "repair", RepairDraftBody(brand, change: b => b["fileIds"] = photos.ToArray()), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("fileIds", await Fields(response));
    }

    [Fact]
    public async Task BOR_01_the_photos_of_a_draft_are_linked_to_it_and_the_24_hour_cleanup_does_not_delete_them_while_it_is_open()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photo = await UploadBotPhoto(api, key);
        var stray = await UploadBotPhoto(api, key); // una foto que ningún borrador reclamó
        AdvanceClock(api, TimeSpan.FromHours(1));

        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand, change: b => b["fileIds"] = new[] { photo }), key);

        Assert.Equal(1, await FileCount(api, "OrderDraft", draft.Id));
        AdvanceClock(api, TimeSpan.FromHours(23.5)); // las fotos tienen 24 h 30 min; el borrador, 23 h 30 min y sigue abierto
        using (var scope = api.Factory.Services.CreateScope())
        {
            var deleted = await scope.ServiceProvider.GetRequiredService<Flt.Application.Files.IFileService>().DeleteOrphansAsync(CancellationToken.None);
            Assert.Equal(1, deleted); // solo la foto sin borrador
        }

        Assert.Equal(1, await Query(api, db => db.Files.CountAsync(f => f.Id == photo)));
        Assert.Equal(0, await Query(api, db => db.Files.CountAsync(f => f.Id == stray)));
    }

    [Fact]
    public async Task BOR_01_the_bot_photo_endpoint_checks_the_content_of_the_file_and_needs_the_key_and_a_conversation()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        using var notImage = new MultipartFormDataContent { { new ByteArrayContent("esto no es una imagen"u8.ToArray()), "file", "foto.png" } };
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/files") { Content = notImage };
        request.Headers.Add("X-Api-Key", key);
        request.Headers.Add("X-Conversation-Id", Conversation);
        var rejected = await api.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("ARCHIVO_INVALIDO", await Code(rejected));

        var photo = await UploadBotPhoto(api, key);
        var stored = await Query(api, db => db.Files.AsNoTracking().SingleAsync(f => f.Id == photo));
        Assert.Equal(FilePurpose.CustomerPhoto, stored.Purpose);
        Assert.False(stored.IsLinked);
        var keyId = await Query(api, db => db.ApiKeys.Select(k => k.Id).SingleAsync());
        Assert.NotNull(stored.UploadConversationId);
        Assert.False(stored.IsUploadedBy(keyId, Conversation)); // se guarda la referencia de la conversación, no su identificador
        Assert.DoesNotContain("conversacion", stored.UploadConversationId);

        using var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "x.png" } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.PostAsync("/v1/bot/files", form)).StatusCode);
        using var noConversation = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "x.png" } };
        var missing = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/files") { Content = noConversation };
        missing.Headers.Add("X-Api-Key", key);
        Assert.Equal("CONVERSACION_REQUERIDA", await Code(await api.Client.SendAsync(missing)));
    }

    [Fact]
    public async Task BOR_03_repeating_the_creation_returns_the_same_draft_and_the_same_link_and_stores_one()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var body = InstallationDraftBody([Item(intercom)], "whatsapp-1-1");

        var first = await CreateDraft(api, "installation", body, key);
        var second = await CreateDraft(api, "installation", body, key);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Link, second.Link);
        Assert.Equal(first.Body.GetProperty("expiresAt").GetString(), second.Body.GetProperty("expiresAt").GetString());
        Assert.Equal(1, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_03_a_retry_still_returns_the_same_draft_when_the_stock_changed_or_the_conversation_is_at_the_limit()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 2);
        var first = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)], "k-1"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-2"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-3"), key);
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            await db.Products.Where(p => p.Id == intercom).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 0));
        }

        var retry = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom, 2)], "k-1"), key);

        Assert.Equal(first.Id, retry.Id);
        Assert.Equal(3, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_03_another_code_makes_another_draft_and_the_same_code_in_another_key_is_independent()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api, "una");
        var other = await NewKey(api, "otra");
        var intercom = await NewProduct(api);
        var body = InstallationDraftBody([Item(intercom)], "same-code");

        var first = await CreateDraft(api, "installation", body, key);
        var second = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "other-code"), key);
        var third = await CreateDraft(api, "installation", body, other);

        Assert.Equal(3, new[] { first.Id, second.Id, third.Id }.Distinct().Count());
        Assert.Equal(3, new[] { first.Link, second.Link, third.Link }.Distinct().Count());
    }

    [Fact]
    public async Task BOR_03_the_same_code_from_another_conversation_never_receives_the_link_of_the_first()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var mine = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "shared-code"), key, "conversacion-a");

        var other = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "shared-code"), key, "conversacion-b");

        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal("BORRADOR_CODIGO_REPETIDO", await Code(other));
        Assert.DoesNotContain(mine.Code, await other.Content.ReadAsStringAsync());
        Assert.Equal(1, await DraftCount(api));
        // Su dueña sí repite.
        Assert.Equal(mine.Id, (await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "shared-code"), key, "conversacion-a")).Id);
    }

    [Fact]
    public async Task BOR_03_a_retry_after_the_signing_key_changed_is_a_conflict_not_a_dead_link()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var first = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "rot"), key);
        // Con otra clave de firma el código que se calcularía ya no es el guardado: se simula cambiando la huella guardada.
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>();
            await db.OrderDrafts.Where(d => d.Id == first.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.TokenHash, new string('a', 64)));
        }

        var retry = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "rot"), key);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("BORRADOR_CODIGO_REPETIDO", await Code(retry));
        Assert.DoesNotContain(first.Code, await retry.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task BOR_03_the_same_code_for_another_type_of_draft_is_a_conflict_not_a_silent_mix()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var brand = await KocomId(api.Client);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "dup"), key);

        var response = await PostDraft(api, "repair", RepairDraftBody(brand, "dup"), key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("BORRADOR_CODIGO_REPETIDO", await Code(response));
        Assert.Equal(1, await DraftCount(api));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("con espacio")]
    public async Task BOR_03_a_creation_without_a_valid_code_is_rejected(string? idempotencyKey)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], idempotencyKey!), key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("idempotencyKey", await Fields(response));
    }

    [Fact]
    public async Task BOR_11_a_requested_day_among_the_next_14_with_published_hours_is_saved_and_holds_nothing()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b["requestedDate"] = Tomorrow.ToString("yyyy-MM-dd")), key);

        Assert.Equal(Tomorrow.ToString("yyyy-MM-dd"), draft.Body.GetProperty("requestedDate").GetString());
        Assert.Equal(Tomorrow, (await DraftOf(api, draft.Id)).RequestedDate);
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
    }

    [Theory]
    [InlineData(-1, "ayer")]
    [InlineData(14, "dentro de 14 días")]
    [InlineData(30, "dentro de un mes")]
    [InlineData(2, "un día sin horas publicadas")]
    public async Task BOR_11_a_day_outside_the_next_14_or_without_published_hours_is_rejected_with_a_fixed_code(int offset, string why)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        var response = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], change: b => b["requestedDate"] = Today.AddDays(offset).ToString("yyyy-MM-dd")), key);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, why);
        Assert.Equal("BORRADOR_DIA_INVALIDO", await Code(response));
        Assert.Contains("requestedDate", await Fields(response));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_11_a_day_that_is_not_a_date_is_rejected_and_an_hour_is_not_accepted_as_a_day()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);

        foreach (var (text, i) in new[] { "mañana", "2026-03-11 10:00", "11/03/2026" }.Select((t, i) => (t, i)))
            Assert.Equal("BORRADOR_DIA_INVALIDO", await Code(await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], $"d{i}", b => b["requestedDate"] = text), key)));
    }

    [Fact]
    public async Task BOR_11_an_electronics_day_is_checked_against_the_hours_of_that_point()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var withHours = await NewPoint(api, name: "Con horas");
        var withoutHours = await NewPoint(api, name: "Sin horas", publish: false);
        var phone = await NewElectronic(api);
        var day = Tomorrow.ToString("yyyy-MM-dd");

        var ok = await PostDraft(api, "electronics", ElectronicsDraftBody(withHours, [Item(phone)], "a", b => b["requestedDate"] = day), key);
        var bad = await PostDraft(api, "electronics", ElectronicsDraftBody(withoutHours, [Item(phone)], "b", b => b["requestedDate"] = day), key);

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal("BORRADOR_DIA_INVALIDO", await Code(bad));
    }

    [Fact]
    public async Task BOR_08_a_fourth_open_draft_in_the_same_conversation_is_a_429_with_a_fixed_code_and_another_conversation_is_not_affected()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        for (var i = 1; i <= 3; i++) await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], $"k-{i}"), key);

        var fourth = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-4"), key);

        Assert.Equal(HttpStatusCode.TooManyRequests, fourth.StatusCode);
        Assert.Equal("BORRADORES_ABIERTOS_MAXIMOS", await Code(fourth));
        Assert.False(string.IsNullOrWhiteSpace((await Json(fourth)).GetProperty("message").GetString()));
        Assert.Equal(3, await DraftCount(api));
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-5"), key, "otra-conversacion");
    }

    [Fact]
    public async Task BOR_08_expired_or_revoked_drafts_no_longer_count_as_open()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        var first = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-1"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-2"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-3"), key);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-4"), key)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{first.Id}")).StatusCode);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-4"), key);

        AdvanceClock(api, TimeSpan.FromHours(25));
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-5"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-6"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-7"), key);
    }

    [Fact]
    public async Task BOR_08_more_creations_than_the_limit_of_a_conversation_get_a_429_even_when_few_are_open()
    {
        using var api = await CreateDrafts(s => s["RateLimits:ChatbotDrafts:PermitLimit"] = "2");
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);

        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-1"), key);
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-2"), key);
        var third = await PostDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-3"), key);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("DEMASIADAS_SOLICITUDES", await Code(third));
        Assert.True(third.Headers.Contains("Retry-After"));
        await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "k-4"), key, "otra-conversacion"); // otra conversación: otro contador
    }

    [Theory]
    [InlineData("GET", "/v1/panel/drafts")]
    [InlineData("POST", "/v1/panel/drafts/revoke-open")]
    [InlineData("GET", "/v1/panel/orders")]
    [InlineData("GET", "/v1/panel/api-keys")]
    [InlineData("GET", "/v1/bot/orders/0001")]
    public async Task BOR_07_the_key_cannot_read_orders_manage_drafts_or_enter_the_panel(string method, string url)
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);

        var response = await Bot(api, new HttpMethod(method), url, key);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
    }

    [Fact]
    public async Task BOR_07_the_key_cannot_delete_a_draft_or_hold_an_hour_or_approve_an_appointment()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)]), key);

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}"), (HttpMethod.Post, $"/v1/panel/orders/{Guid.NewGuid()}/approve"),
                     (HttpMethod.Post, "/v1/bot/holds"), (HttpMethod.Post, "/v1/visits/holds"),
                 })
        {
            var response = await Bot(api, method, url, key, new { });
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(DraftStatus.Open, (await DraftOf(api, draft.Id)).Status);
    }
}
