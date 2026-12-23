using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

/// <summary>TIE-03, TIE-04 (026): las reglas del comprobante y de la entrega, sin base de datos ni reloj.</summary>
public class PaymentProofRulesTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Verifier = Guid.NewGuid();

    private static PaymentProof NewProof() => PaymentProof.Create(Guid.NewGuid(), Guid.NewGuid(), Now);

    [Fact]
    public void A_new_proof_waits_for_review_without_a_reason_or_a_verifier()
    {
        var proof = NewProof();

        Assert.Equal((ProofStatus.PendingReview, null, null, null, Now), (proof.Status, proof.RejectionReason, proof.VerifiedById, proof.VerifiedAtUtc, proof.UploadedAtUtc));
    }

    [Fact]
    public void Approving_records_who_and_when_and_it_is_final()
    {
        var proof = NewProof();

        proof.Approve(Verifier, Now.AddMinutes(5));

        Assert.Equal((ProofStatus.Approved, Verifier, Now.AddMinutes(5)), (proof.Status, proof.VerifiedById, proof.VerifiedAtUtc));
        Assert.Throws<InvalidOperationException>(() => proof.Approve(Verifier, Now));
        Assert.Throws<InvalidOperationException>(() => proof.Reject("Tarde", Verifier, Now));
    }

    [Fact]
    public void Rejecting_keeps_the_trimmed_reason_and_it_is_final()
    {
        var proof = NewProof();

        proof.Reject("  No se ve el monto  ", Verifier, Now.AddMinutes(1));

        Assert.Equal((ProofStatus.Rejected, "No se ve el monto"), (proof.Status, proof.RejectionReason));
        Assert.Throws<InvalidOperationException>(() => proof.Approve(Verifier, Now));
        Assert.Throws<InvalidOperationException>(() => proof.Reject("Otra", Verifier, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public void Rejecting_without_a_reason_is_refused_and_the_proof_keeps_waiting(string? reason)
    {
        var proof = NewProof();

        Assert.Throws<ArgumentException>(() => proof.Reject(reason, Verifier, Now));

        Assert.Equal((ProofStatus.PendingReview, null), (proof.Status, proof.RejectionReason));
    }

    [Fact]
    public void The_reason_goes_up_to_300_letters()
    {
        var proof = NewProof();
        Assert.Throws<ArgumentException>(() => proof.Reject(new string('a', 301), Verifier, Now));

        proof.Reject(new string('a', 300), Verifier, Now);

        Assert.Equal(300, proof.RejectionReason!.Length);
        Assert.Equal(300, PaymentProof.MaxReasonLength);
    }

    [Theory]
    [InlineData(PaymentMethod.Transfer, OrderStatus.Pending, false, true)]
    [InlineData(PaymentMethod.Transfer, OrderStatus.Confirmed, false, true)]
    [InlineData(PaymentMethod.Transfer, OrderStatus.EnRoute, false, true)]
    [InlineData(PaymentMethod.Transfer, OrderStatus.Pending, true, false)]
    [InlineData(PaymentMethod.Transfer, OrderStatus.Closed, false, false)]
    [InlineData(PaymentMethod.Transfer, OrderStatus.Cancelled, false, false)]
    [InlineData(PaymentMethod.Cash, OrderStatus.Pending, false, false)]
    [InlineData(PaymentMethod.Cash, OrderStatus.Confirmed, false, false)]
    public void A_proof_is_accepted_only_for_an_open_transfer_order_without_an_approved_proof(PaymentMethod method, OrderStatus status, bool approved, bool expected)
        => Assert.Equal(expected, PaymentProofRules.AcceptsUpload(method, status, approved));

    [Theory]
    [InlineData(OrderStatus.Pending, true)]
    [InlineData(OrderStatus.Confirmed, true)]
    [InlineData(OrderStatus.Closed, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void A_proof_is_verified_while_the_order_is_open(OrderStatus status, bool expected)
        => Assert.Equal(expected, PaymentProofRules.CanVerify(status));

    [Theory]
    [InlineData(PaymentMethod.Cash, 37000, 37000, false, true)]
    [InlineData(PaymentMethod.Cash, 0, 37000, false, false)]
    [InlineData(PaymentMethod.Cash, 36999.99, 37000, false, false)]
    [InlineData(PaymentMethod.Transfer, 37000, 37000, true, true)]
    [InlineData(PaymentMethod.Transfer, 37000, 37000, false, false)]
    [InlineData(PaymentMethod.Transfer, 0, 37000, true, false)]
    public void A_store_order_is_paid_with_the_cash_or_with_an_approved_proof(PaymentMethod method, double paid, double total, bool approved, bool expected)
        => Assert.Equal(expected, PaymentProofRules.IsStorePaid(method, (decimal)paid, (decimal)total, approved));

    // ---- entregar ----

    private static Order NewStoreOrder() => Order.CreateStore(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), Guid.NewGuid(), Now.AddDays(1), 1000m, PaymentMethod.Cash, "v1", "code", Now);

    [Fact]
    public void Delivering_closes_the_order_with_its_closing_date()
    {
        var order = NewStoreOrder();

        order.Deliver(paymentConfirmed: true, Now.AddDays(1));

        Assert.Equal((OrderStatus.Closed, (DateTime?)Now.AddDays(1), false), (order.Status, order.ClosedAtUtc, order.IsOpen));
    }

    [Fact]
    public void Delivering_without_the_payment_changes_nothing()
    {
        var order = NewStoreOrder();

        Assert.Throws<InvalidOperationException>(() => order.Deliver(paymentConfirmed: false, Now));

        Assert.Equal((OrderStatus.Pending, null), (order.Status, order.ClosedAtUtc));
    }

    [Fact]
    public void Only_a_pending_store_order_is_delivered_and_only_once()
    {
        var delivered = NewStoreOrder();
        delivered.Deliver(true, Now);
        var cancelled = NewStoreOrder();
        cancelled.Cancel(Now);
        var repair = Order.CreateRepair(Guid.NewGuid(), 2, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.5, -69.8, 5m, 1000m, 250m, 1250m, PaymentMethod.Cash, "v1", "c2", Now);

        Assert.Throws<InvalidOperationException>(() => delivered.Deliver(true, Now));
        Assert.Throws<InvalidOperationException>(() => cancelled.Deliver(true, Now));
        Assert.Throws<InvalidOperationException>(() => repair.Deliver(true, Now));
    }

    [Fact]
    public void A_delivered_order_is_not_due_for_release_ever()
    {
        var order = NewStoreOrder();
        order.Deliver(true, Now);

        Assert.False(StoreOrderRules.IsDueForRelease(order.Type, order.Status, order.PickupAtUtc, Now.AddDays(30)));
    }

    // ---- el pago del comprobante ----

    [Fact]
    public void A_payment_from_a_proof_is_a_transfer_with_the_proof_id()
    {
        var orderId = Guid.NewGuid();
        var proofId = Guid.NewGuid();

        var payment = Payment.CreateFromProof(orderId, proofId, 37000m, Verifier, Now);

        Assert.Equal((orderId, proofId, 37000m, PaymentMethod.Transfer, Verifier), (payment.OrderId, payment.ProofId, payment.Amount, payment.Method, payment.RegisteredById));
        Assert.Null(payment.InvoiceId);
        Assert.Throws<ArgumentException>(() => Payment.CreateFromProof(orderId, proofId, 0m, Verifier, Now));
    }
}
