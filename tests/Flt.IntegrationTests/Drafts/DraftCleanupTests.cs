using Flt.Domain.Drafts;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Drafts;

/// <summary>BOR-08: los borradores vencidos y sus fotos se borran a los 5 días de caducar; la orden completada no se toca.</summary>
public class DraftCleanupTests : DraftTestBase
{
    [Fact]
    public async Task BOR_08_the_task_marks_an_expired_draft_and_keeps_it_with_its_photo_until_five_days_after()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        var objectKey = await Query(api, db => db.Files.Where(f => f.Id == photo).Select(f => f.Key).SingleAsync());

        AdvanceClock(api, TimeSpan.FromHours(24) + TimeSpan.FromDays(5) - TimeSpan.FromMinutes(1));
        var purged = await Purge(api);

        Assert.Equal(0, purged);
        Assert.Equal(DraftStatus.Expired, (await DraftOf(api, draft.Id)).Status);
        Assert.Equal(1, await FileCount(api, "OrderDraft", draft.Id));
        Assert.True(api.Storage.Objects.ContainsKey(objectKey));
    }

    [Fact]
    public async Task BOR_08_five_days_after_it_expires_the_draft_and_its_photos_are_deleted_from_the_database_and_the_storage()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        var objectKey = await Query(api, db => db.Files.Where(f => f.Id == photo).Select(f => f.Key).SingleAsync());
        Assert.True(api.Storage.Objects.ContainsKey(objectKey));

        AdvanceClock(api, TimeSpan.FromHours(24) + TimeSpan.FromDays(5));
        var purged = await Purge(api);

        Assert.Equal(1, purged);
        Assert.Equal(0, await DraftCount(api));
        Assert.Equal(0, await Query(api, db => db.Files.CountAsync()));
        Assert.False(api.Storage.Objects.ContainsKey(objectKey));
        Assert.Equal(0, await Purge(api)); // repetir no hace nada
    }

    [Fact]
    public async Task BOR_08_a_draft_that_is_still_open_or_expired_for_less_than_five_days_is_not_purged_and_a_revoked_one_goes_with_the_same_schedule()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var intercom = await NewProduct(api, stock: 50);
        var revoked = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "r"), key);
        await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{revoked.Id}");
        AdvanceClock(api, TimeSpan.FromDays(3));
        var recent = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], "n"), key);

        AdvanceClock(api, TimeSpan.FromDays(3)); // la anulada se creó hace 6 días: caducó hace exactamente 5; la otra caduca en 1 día
        Assert.Equal(1, await Purge(api));
        Assert.Equal(0, await Query(api, db => db.OrderDrafts.CountAsync(d => d.Id == revoked.Id)));
        Assert.Equal(1, await Query(api, db => db.OrderDrafts.CountAsync(d => d.Id == recent.Id)));
    }

    [Fact]
    public async Task BOR_08_a_completed_draft_is_purged_too_but_its_order_and_its_photos_are_not_touched()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await CompleteLink(api, draft.Code, CompleteBody(await HoldTomorrow(api)))).StatusCode);
        var order = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        var objectKey = await Query(api, db => db.Files.Where(f => f.Id == photo).Select(f => f.Key).SingleAsync());

        AdvanceClock(api, TimeSpan.FromHours(24) + TimeSpan.FromDays(5));
        var purged = await Purge(api);

        Assert.Equal(1, purged);
        Assert.Equal(0, await DraftCount(api));
        var kept = await Query(api, db => db.Orders.AsNoTracking().SingleAsync());
        Assert.Equal((order.Id, OrderChannel.Chatbot, draft.Id), (kept.Id, kept.Channel, kept.DraftId));
        Assert.Equal(1, await FileCount(api, "Order", order.Id));
        Assert.True(api.Storage.Objects.ContainsKey(objectKey));
        Assert.Equal(1, await Query(api, db => db.RepairRequests.CountAsync()));
    }

    [Fact]
    public async Task BOR_08_if_the_storage_fails_the_draft_stays_for_the_next_round()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var photo = await UploadBotPhoto(api, key);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), change: b => b["fileIds"] = new[] { photo }), key);
        AdvanceClock(api, TimeSpan.FromHours(24) + TimeSpan.FromDays(5));
        api.Storage.Fails = true;

        Assert.Equal(0, await Purge(api));
        Assert.Equal(1, await DraftCount(api));
        Assert.Equal(1, await FileCount(api, "OrderDraft", draft.Id));

        api.Storage.Fails = false;
        Assert.Equal(1, await Purge(api));
        Assert.Equal(0, await DraftCount(api));
    }

    [Fact]
    public async Task BOR_08_the_draft_does_not_enter_the_customer_data_erasure_because_it_never_holds_customer_data()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client)), key);

        var stored = await DraftOf(api, draft.Id);

        // No tiene cliente, ni orden, ni dirección: la tabla solo guarda lo que el cliente pidió.
        Assert.Null(stored.OrderId);
        Assert.Equal(0, await Query(api, db => db.Customers.CountAsync()));
        var columns = typeof(OrderDraft).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToArray();
        Assert.DoesNotContain(columns, c => c.Contains("customer") || c.Contains("phone") || c.Contains("email") || c.Contains("address") || c.Contains("name"));
    }
}
