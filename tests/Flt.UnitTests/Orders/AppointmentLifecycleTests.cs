using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

public class AppointmentLifecycleTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Now.AddHours(21);

    private static Appointment Pending() => Appointment.Create(Area.Intercom, Start, Start.AddHours(1), 18.48, -69.83, null, Now, Guid.NewGuid());

    [Fact]
    public void Rejecting_keeps_the_reason_and_frees_the_hour()
    {
        var a = Pending();
        a.Reject("No hay técnico.");
        Assert.Equal(AppointmentStatus.Rejected, a.Status);
        Assert.Equal("No hay técnico.", a.RejectionReason);
        Assert.False(a.OccupiesSlot);
        Assert.Throws<InvalidOperationException>(() => a.Reject("otra vez"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Motivo  ", "Motivo")]
    public void A_reason_is_trimmed_and_cannot_be_empty(string? input, string? expected) => Assert.Equal(expected, Appointment.CleanReason(input));

    [Fact]
    public void A_reason_over_300_letters_is_not_valid() => Assert.Null(Appointment.CleanReason(new string('x', 301)));

    [Fact]
    public void A_proposal_moves_the_hour_keeps_the_original_and_expires_in_24_hours()
    {
        var a = Pending();
        a.Propose(Start.AddDays(1), Start.AddDays(1).AddHours(1), 20, Now);

        Assert.Equal(AppointmentStatus.Proposed, a.Status);
        Assert.Equal(Start, a.RequestedStartUtc);
        Assert.Equal(Start.AddDays(1), a.StartUtc);
        Assert.Equal(Now.AddHours(24), a.ProposalExpiresAtUtc);
        Assert.True(a.OccupiesSlotAt(Now.AddHours(23)));
        Assert.False(a.OccupiesSlotAt(Now.AddHours(24)));
        Assert.True(a.IsProposalExpired(Now.AddHours(24)));
    }

    [Fact]
    public void Only_a_pending_appointment_gets_a_proposal()
    {
        var a = Pending();
        a.Approve();
        Assert.Throws<InvalidOperationException>(() => a.Propose(Start.AddDays(1), Start.AddDays(1).AddHours(1), null, Now));
    }

    [Fact]
    public void Accepting_approves_and_an_expired_proposal_cannot_be_accepted()
    {
        var a = Pending();
        a.Propose(Start.AddDays(1), Start.AddDays(1).AddHours(1), null, Now);
        Assert.Throws<InvalidOperationException>(() => a.AcceptProposal(Now.AddHours(24)));
        a.AcceptProposal(Now.AddHours(23));
        Assert.Equal(AppointmentStatus.Approved, a.Status);
    }

    [Fact]
    public void Declining_a_proposal_cancels_it() { var a = Pending(); a.Propose(Start.AddDays(1), Start.AddDays(1).AddHours(1), null, Now); a.DeclineProposal(); Assert.Equal(AppointmentStatus.Cancelled, a.Status); }

    [Fact]
    public void The_customer_cancels_up_to_exactly_6_hours_before()
    {
        var a = Pending();
        Assert.True(a.CanBeCancelledByCustomer(Start.AddHours(-6)));
        Assert.False(a.CanBeCancelledByCustomer(Start.AddHours(-6).AddMinutes(1)));
        Assert.False(a.CanBeCancelledByCustomer(Start.AddMinutes(-1)));
        a.Approve();
        Assert.True(a.CanBeCancelledByCustomer(Start.AddHours(-7)));
        a.Cancel();
        Assert.False(a.CanBeCancelledByCustomer(Start.AddHours(-7)));
    }

    [Fact]
    public void A_proposal_is_answered_not_cancelled_by_the_customer()
    {
        var a = Pending();
        a.Propose(Start.AddDays(1), Start.AddDays(1).AddHours(1), null, Now);
        Assert.False(a.CanBeCancelledByCustomer(Now));
    }
}

public class OrderLifecycleTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static Order NewOrder() => Order.CreateRepair(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.4, -69.8,
        8.4m, 1000m, 420m, 1420m, PaymentMethod.Cash, "1", "codigo", new DateTime(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void The_order_goes_from_pending_to_closed_in_order()
    {
        var o = NewOrder();
        Assert.Throws<InvalidOperationException>(o.Evaluate);
        o.Confirm();
        Assert.Throws<InvalidOperationException>(() => o.Close(true, Now));
        o.Evaluate();
        o.Close(true, Now);
        Assert.Equal(OrderStatus.Closed, o.Status);
    }

    [Fact]
    public void REP_05_it_does_not_close_without_the_payment()
    {
        var o = NewOrder();
        o.Confirm();
        o.Evaluate();
        Assert.Throws<InvalidOperationException>(() => o.Close(false, Now));
        Assert.Equal(OrderStatus.Evaluated, o.Status);
    }

    [Fact]
    public void Only_a_pending_or_confirmed_order_is_cancelled()
    {
        var o = NewOrder();
        o.Cancel(Now);
        Assert.Equal(OrderStatus.Cancelled, o.Status);
        Assert.Throws<InvalidOperationException>(() => o.Cancel(Now));
        var evaluated = NewOrder();
        evaluated.Confirm();
        evaluated.Evaluate();
        Assert.Throws<InvalidOperationException>(() => evaluated.Cancel(Now));
    }

    [Fact]
    public void A_payment_needs_a_positive_amount()
    {
        Assert.Throws<ArgumentException>(() => Payment.Create(Guid.NewGuid(), 0, PaymentMethod.Cash, null, DateTime.UtcNow));
        Assert.Equal(1420m, Payment.Create(Guid.NewGuid(), 1420m, PaymentMethod.Cash, null, DateTime.UtcNow).Amount);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(" Nota ", "Nota")]
    public void A_note_is_trimmed_and_cannot_be_empty(string? input, string? expected) => Assert.Equal(expected, OrderNote.Clean(input));
}
