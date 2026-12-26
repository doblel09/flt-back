using Flt.Domain.Drafts;

namespace Flt.UnitTests.Drafts;

/// <summary>Reglas del borrador de orden (028.5): estados, caducidad, huella del código y anulación.</summary>
public class OrderDraftRulesTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] Key = OrderDraft.DeriveCodeKey("clave-secreta-solo-para-pruebas-0123456789");

    private static OrderDraft NewDraft(DateTime? now = null, string code = "codigo-de-prueba", string key = "conv-1-1", DateOnly? day = null)
        => OrderDraft.Create(Guid.NewGuid(), DraftType.Installation, "{}", code, key, Guid.NewGuid(), "conv-1", day, now ?? Now);

    [Fact]
    public void BOR_06_a_new_draft_is_open_and_expires_24_hours_after_it_was_created()
    {
        var draft = NewDraft();

        Assert.Equal(DraftStatus.Open, draft.Status);
        Assert.Equal(Now.AddHours(24), draft.ExpiresAtUtc);
        Assert.Null(draft.OrderId);
        Assert.Null(draft.CompletedAtUtc);
    }

    [Fact]
    public void BOR_06_it_is_usable_until_one_second_before_the_expiration_and_expired_from_then_on()
    {
        var draft = NewDraft();

        Assert.True(draft.IsUsableAt(Now.AddHours(24).AddSeconds(-1)));
        Assert.False(draft.IsUsableAt(Now.AddHours(24)));
        Assert.Equal(DraftStatus.Expired, draft.StatusAt(Now.AddHours(24)));
        Assert.Equal(DraftStatus.Open, draft.Status); // la tarea de fondo es quien lo marca
    }

    [Fact]
    public void BOR_06_the_task_marks_only_the_expired_ones_and_only_once()
    {
        var draft = NewDraft();

        Assert.False(draft.MarkExpired(Now.AddHours(23)));
        Assert.True(draft.MarkExpired(Now.AddHours(24)));
        Assert.False(draft.MarkExpired(Now.AddHours(25)));
        Assert.Equal(DraftStatus.Expired, draft.Status);
    }

    [Fact]
    public void BOR_06_only_the_hash_of_the_code_is_kept_and_it_is_a_sha256_in_lowercase_hex()
    {
        var draft = NewDraft(code: "mi-codigo");

        Assert.Equal(64, draft.TokenHash.Length);
        Assert.Equal(OrderDraft.ComputeHash("mi-codigo"), draft.TokenHash);
        Assert.Equal(draft.TokenHash.ToLowerInvariant(), draft.TokenHash);
        Assert.DoesNotContain("mi-codigo", draft.TokenHash);
        Assert.NotEqual(OrderDraft.ComputeHash("mi-codigo"), OrderDraft.ComputeHash("mi-codigp"));
    }

    [Fact]
    public void BOR_06_the_code_of_a_draft_is_256_bits_of_url_safe_text_that_does_not_repeat_between_drafts()
    {
        var first = OrderDraft.ComputeCode(Key, Guid.NewGuid());
        var second = OrderDraft.ComputeCode(Key, Guid.NewGuid());

        Assert.Equal(43, first.Length); // 32 bytes en base64url, sin relleno
        Assert.Matches("^[A-Za-z0-9_-]{43}$", first);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void BOR_03_the_same_draft_and_the_same_server_key_give_the_same_code_and_another_key_does_not()
    {
        var id = Guid.NewGuid();

        Assert.Equal(OrderDraft.ComputeCode(Key, id), OrderDraft.ComputeCode(Key, id));
        Assert.NotEqual(OrderDraft.ComputeCode(Key, id), OrderDraft.ComputeCode(OrderDraft.DeriveCodeKey("otra-clave-secreta-0123456789-abcdefgh"), id));
    }

    [Fact]
    public void BOR_05_only_an_open_draft_completes_and_it_keeps_its_order()
    {
        var draft = NewDraft();
        var orderId = Guid.NewGuid();

        draft.Complete(orderId, Now.AddMinutes(5));

        Assert.Equal(DraftStatus.Completed, draft.Status);
        Assert.Equal(orderId, draft.OrderId);
        Assert.Equal(Now.AddMinutes(5), draft.CompletedAtUtc);
        Assert.False(draft.IsUsableAt(Now.AddMinutes(6)));
        Assert.Throws<InvalidOperationException>(() => draft.Complete(Guid.NewGuid(), Now.AddMinutes(6)));
    }

    [Fact]
    public void BOR_05_a_revoked_or_expired_draft_does_not_complete()
    {
        var revoked = NewDraft();
        revoked.Revoke(Now.AddMinutes(1));
        var expired = NewDraft();
        expired.MarkExpired(Now.AddHours(25));

        Assert.Throws<InvalidOperationException>(() => revoked.Complete(Guid.NewGuid(), Now.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(() => expired.Complete(Guid.NewGuid(), Now.AddHours(26)));
    }

    [Fact]
    public void BOR_12_revoking_an_open_draft_works_once_and_repeating_changes_nothing()
    {
        var draft = NewDraft();

        Assert.True(draft.Revoke(Now.AddMinutes(1)));
        Assert.Equal(DraftStatus.Revoked, draft.Status);
        Assert.False(draft.Revoke(Now.AddMinutes(2)));
        Assert.Equal(DraftStatus.Revoked, draft.Status);
        Assert.False(draft.IsUsableAt(Now.AddMinutes(3)));
    }

    [Fact]
    public void BOR_12_an_expired_or_completed_draft_is_not_changed_by_revoking_it()
    {
        var expired = NewDraft();
        var completed = NewDraft();
        completed.Complete(Guid.NewGuid(), Now);

        Assert.False(expired.Revoke(Now.AddHours(30)));
        Assert.False(completed.Revoke(Now.AddHours(1)));
        Assert.Equal(DraftStatus.Completed, completed.Status);
    }

    [Fact]
    public void BOR_08_a_draft_is_purgeable_exactly_five_days_after_it_expires()
    {
        var draft = NewDraft();
        var expires = Now.AddHours(24);

        Assert.False(draft.IsPurgeableAt(expires.AddDays(5).AddSeconds(-1)));
        Assert.True(draft.IsPurgeableAt(expires.AddDays(5)));
        Assert.True(draft.IsPurgeableAt(expires.AddDays(2), TimeSpan.FromDays(1)));
    }

    [Theory]
    [InlineData("conv-1-1", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("con espacio", false)]
    [InlineData("ñandú", false)]
    public void BOR_03_the_creation_code_is_a_visible_text_without_spaces(string? key, bool valid)
        => Assert.Equal(valid, OrderDraft.IsValidIdempotencyKey(key));

    [Fact]
    public void BOR_03_the_creation_code_has_at_most_100_characters()
    {
        Assert.True(OrderDraft.IsValidIdempotencyKey(new string('a', 100)));
        Assert.False(OrderDraft.IsValidIdempotencyKey(new string('a', 101)));
    }

    [Fact]
    public void BOR_01_a_draft_without_a_code_a_conversation_or_a_valid_creation_code_is_not_created()
    {
        Assert.Throws<ArgumentException>(() => NewDraft(code: " "));
        Assert.Throws<ArgumentException>(() => NewDraft(key: "tiene espacio"));
        Assert.Throws<ArgumentException>(() => OrderDraft.Create(Guid.NewGuid(), DraftType.Repair, "{}", "c", "k", Guid.NewGuid(), "", null, Now));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("Phone")]
    [InlineData("EMAIL")]
    [InlineData("address")]
    [InlineData("city")]
    [InlineData("latitude")]
    public void BOR_01_the_personal_field_names_are_recognized_in_any_case(string field) => Assert.True(DraftPersonalFields.IsPersonal(field));

    [Theory]
    [InlineData("model")]
    [InlineData("items")]
    [InlineData("price")]
    public void BOR_01_the_other_names_are_not_personal_fields(string field) => Assert.False(DraftPersonalFields.IsPersonal(field));

    [Theory]
    [InlineData("llámame al 809 555 0100", true)]
    [InlineData("mi número es 8095550100", true)]
    [InlineData("(829) 555-0100", true)]
    [InlineData("escríbeme a ana@correo.com", true)]
    [InlineData("el timbre no suena y el modelo es KS-100", false)]
    [InlineData("tiene 3 años, 2 botones y el código 12345", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void BOR_01_a_phone_or_an_email_written_in_free_text_is_detected(string? text, bool personal)
        => Assert.Equal(personal, DraftPersonalFields.LooksLikePersonalData(text));
}
