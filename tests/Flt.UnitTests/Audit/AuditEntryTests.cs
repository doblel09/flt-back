using Flt.Domain;

namespace Flt.UnitTests.Audit;

/// <summary>SEG-03: el historial guarda quién, qué y cuándo.</summary>
public class AuditEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid Who = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void It_records_who_what_and_when()
    {
        var entry = AuditEntry.Record("DistanceRate", "rate-1", "Updated", "12.50", "15.00", Who, Now);

        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Equal("DistanceRate", entry.EntityType);
        Assert.Equal("rate-1", entry.EntityId);
        Assert.Equal("Updated", entry.Action);
        Assert.Equal("12.50", entry.OldValue);
        Assert.Equal("15.00", entry.NewValue);
        Assert.Equal(Who, entry.UserId);
        Assert.Equal(Now, entry.CreatedAt);
    }

    [Fact]
    public void A_creation_has_no_previous_value_and_the_system_has_no_user()
    {
        var entry = AuditEntry.Record("Invoice", "42", "Created", null, "total 1200.00", null, Now);

        Assert.Null(entry.OldValue);
        Assert.Null(entry.UserId);
    }

    [Fact]
    public void Each_entry_has_its_own_id()
        => Assert.NotEqual(
            AuditEntry.Record("A", "1", "x", null, null, Who, Now).Id,
            AuditEntry.Record("A", "1", "x", null, null, Who, Now).Id);

    [Theory]
    [InlineData("", "1", "Updated")]
    [InlineData("  ", "1", "Updated")]
    [InlineData("Invoice", "", "Updated")]
    [InlineData("Invoice", "1", "")]
    [InlineData("Invoice", "1", "   ")]
    public void The_entity_its_id_and_the_action_are_required(string type, string id, string action)
        => Assert.Throws<ArgumentException>(() => AuditEntry.Record(type, id, action, null, null, Who, Now));

    [Fact]
    public void A_value_that_does_not_fit_is_rejected_instead_of_cut_silently()
    {
        var tooLong = new string('x', AuditEntry.MaxValueLength + 1);

        Assert.Throws<ArgumentException>(() => AuditEntry.Record("A", "1", "x", tooLong, null, Who, Now));
        Assert.Throws<ArgumentException>(() => AuditEntry.Record("A", "1", "x", null, tooLong, Who, Now));
        Assert.NotNull(AuditEntry.Record("A", "1", "x", new string('x', AuditEntry.MaxValueLength), null, Who, Now));
    }

    [Fact]
    public void The_entry_cannot_be_changed_after_it_is_made()
    {
        var setters = typeof(AuditEntry).GetProperties().Where(p => p.SetMethod is { IsPublic: true });

        Assert.Empty(setters);
    }
}
