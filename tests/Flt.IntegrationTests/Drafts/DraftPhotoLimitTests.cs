using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Drafts;

/// <summary>028.5 (BOR-08): como mucho 3 fotos sin reclamar por conversación en <c>POST /v1/bot/files</c>, igual que el máximo de 3 por orden.</summary>
public class DraftPhotoLimitTests : DraftTestBase
{
    private static Task<HttpResponseMessage> TryUpload(OrdersApi api, string key, string conversation = Conversation) => TryUploadBotPhoto(api, key, conversation);

    [Fact]
    public async Task BOR_08_three_unclaimed_photos_are_allowed_and_the_fourth_is_rejected_with_a_fixed_code_and_a_clear_message()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);

        var fourth = await TryUpload(api, key);

        Assert.Equal(HttpStatusCode.TooManyRequests, fourth.StatusCode);
        Assert.Equal("FOTOS_SIN_RECLAMAR_MAXIMAS", await Code(fourth));
        Assert.Equal("Ya hay 3 fotos sin usar en esta conversación. Crea el borrador con ellas o espera a que venzan.", (await Json(fourth)).GetProperty("message").GetString());
        Assert.Equal(3, await Query(api, db => db.Files.CountAsync())); // la rechazada no deja fila
    }

    [Fact]
    public async Task BOR_08_the_photos_of_another_conversation_or_another_key_do_not_count()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var otherKey = await NewKey(api, "otra");
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key, "otra-conversacion");
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, otherKey);

        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key); // esta conversación todavía tiene sus 3

        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key, "otra-conversacion")).StatusCode);
    }

    [Fact]
    public async Task BOR_08_once_a_draft_claims_the_three_photos_three_more_can_be_uploaded()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var photos = new List<Guid>();
        for (var i = 0; i < 3; i++) photos.Add(await UploadBotPhoto(api, key));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);

        await CreateDraft(api, "repair", RepairDraftBody(brand, change: b => b["fileIds"] = photos.ToArray()), key);

        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);
    }

    [Fact]
    public async Task BOR_08_the_photos_of_a_revoked_or_expired_draft_do_not_count_as_unclaimed()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        var brand = await KocomId(api.Client);
        var first = new List<Guid>();
        for (var i = 0; i < 3; i++) first.Add(await UploadBotPhoto(api, key));
        var draft = await CreateDraft(api, "repair", RepairDraftBody(brand, "a", b => b["fileIds"] = first.ToArray()), key);

        Assert.True((await AsAdministrator(api, HttpMethod.Delete, $"/v1/panel/drafts/{draft.Id}")).IsSuccessStatusCode);
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key); // las 3 del borrador anulado ya no cuentan
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);

        AdvanceClock(api, TimeSpan.FromHours(25)); // el borrador vence y se purga con sus fotos; las 3 nuevas vencieron sin dueño
        await Purge(api);
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);
    }

    [Fact]
    public async Task BOR_08_an_unclaimed_photo_older_than_24_hours_no_longer_counts()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);

        AdvanceClock(api, TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1)); // aunque la limpieza aún no las borró

        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryUpload(api, key)).StatusCode);
    }

    [Fact]
    public async Task BOR_08_uploads_from_the_web_do_not_count_against_the_chatbot_limit()
    {
        using var api = await CreateDrafts();
        var key = await NewKey(api);
        for (var i = 0; i < 4; i++) await UploadPhoto(api.Client);

        for (var i = 0; i < 3; i++) await UploadBotPhoto(api, key);
    }
}
