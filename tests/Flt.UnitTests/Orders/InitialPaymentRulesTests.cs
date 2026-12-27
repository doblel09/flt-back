using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

/// <summary>022: las reglas del pago inicial, En camino, Instalada y el cierre con saldo cero.</summary>
public class InitialPaymentRulesTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static Order Equipment(bool confirmed = true)
    {
        var order = Order.CreateEquipment(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.48, -69.83, 8.4m, 420m, 13420m, PaymentMethod.Cash, "1", "code", Now);
        if (confirmed) order.Confirm();
        return order;
    }

    private static Order Repair()
    {
        var order = Order.CreateRepair(Guid.NewGuid(), 2, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.48, -69.83, 8.4m, 1000m, 420m, 1420m, PaymentMethod.Cash, "1", "code", Now);
        order.Confirm();
        return order;
    }

    [Theory]
    [InlineData(0.01, true)]
    [InlineData(5000, true)]
    [InlineData(13420, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(13420.01, false)]
    [InlineData(100.555, false)]
    public void EQU_06_the_initial_payment_is_more_than_zero_and_not_more_than_the_total(double amount, bool expected)
        => Assert.Equal(expected, EquipmentPaymentRules.IsValidInitialAmount((decimal)amount, 13420m));

    [Theory]
    [InlineData(8420, true)]
    [InlineData(1, true)]
    [InlineData(8420.01, false)]
    [InlineData(0, false)]
    public void EQU_07_the_rest_cannot_pass_the_balance(double amount, bool expected)
        => Assert.Equal(expected, EquipmentPaymentRules.IsValidBalancePayment((decimal)amount, 8420m));

    [Fact]
    public void EQU_06_the_initial_payment_is_kept_with_its_invoice_and_the_order_stays_approved()
    {
        var order = Equipment();
        var invoice = Guid.NewGuid();

        order.RegisterInitialPayment(5000m, invoice);

        Assert.Equal((5000m, invoice, OrderStatus.Confirmed, true), (order.InitialPaymentAmount, order.InvoiceId, order.Status, order.HasInitialPayment));
    }

    [Fact]
    public void EQU_06_the_initial_payment_is_registered_only_once()
    {
        var order = Equipment();
        order.RegisterInitialPayment(5000m, Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => order.RegisterInitialPayment(1000m, Guid.NewGuid()));
        Assert.Equal(5000m, order.InitialPaymentAmount);
    }

    [Fact]
    public void EQU_06_the_initial_payment_needs_an_approved_equipment_order()
    {
        Assert.Throws<InvalidOperationException>(() => Equipment(confirmed: false).RegisterInitialPayment(5000m, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => Repair().RegisterInitialPayment(500m, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(13420.5)]
    public void EQU_06_an_invalid_initial_amount_changes_nothing(double amount)
    {
        var order = Equipment();

        Assert.Throws<ArgumentException>(() => order.RegisterInitialPayment((decimal)amount, Guid.NewGuid()));
        Assert.Null(order.InitialPaymentAmount);
        Assert.Null(order.InvoiceId);
    }

    [Fact]
    public void EQU_06_without_the_initial_payment_the_order_does_not_go_en_route()
    {
        var order = Equipment();

        Assert.Throws<InvalidOperationException>(order.MarkEnRoute);
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }

    [Fact]
    public void EQU_06_the_path_is_approved_en_route_installed_closed()
    {
        var order = Equipment();
        order.RegisterInitialPayment(13420m, Guid.NewGuid());

        order.MarkEnRoute();
        Assert.Equal(OrderStatus.EnRoute, order.Status);
        order.MarkInstalled();
        Assert.Equal(OrderStatus.Installed, order.Status);
        order.CloseEquipment(0m, Now);

        Assert.Equal((OrderStatus.Closed, Now), (order.Status, order.ClosedAtUtc));
    }

    [Fact]
    public void EQU_06_the_steps_cannot_be_skipped_or_repeated()
    {
        var order = Equipment();
        order.RegisterInitialPayment(5000m, Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(order.MarkInstalled);
        order.MarkEnRoute();
        Assert.Throws<InvalidOperationException>(order.MarkEnRoute);
        Assert.Throws<InvalidOperationException>(() => order.CloseEquipment(0m, Now));
    }

    [Fact]
    public void EQU_07_the_order_is_not_closed_while_there_is_a_balance()
    {
        var order = Equipment();
        order.RegisterInitialPayment(5000m, Guid.NewGuid());
        order.MarkEnRoute();
        order.MarkInstalled();

        Assert.Throws<InvalidOperationException>(() => order.CloseEquipment(8420m, Now));
        Assert.Equal((OrderStatus.Installed, (DateTime?)null), (order.Status, order.ClosedAtUtc));
    }

    [Fact]
    public void A_repair_order_does_not_use_the_equipment_steps()
    {
        var order = Repair();

        Assert.Throws<InvalidOperationException>(order.MarkEnRoute);
        Assert.Throws<InvalidOperationException>(order.MarkInstalled);
        Assert.Throws<InvalidOperationException>(() => order.CloseEquipment(0m, Now));
    }

    [Theory]
    [InlineData(OrderStatus.Pending, true)]
    [InlineData(OrderStatus.Confirmed, true)]
    [InlineData(OrderStatus.EnRoute, true)]
    [InlineData(OrderStatus.Installed, true)]
    [InlineData(OrderStatus.Closed, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void An_order_en_route_or_installed_is_still_open(OrderStatus status, bool open)
    {
        var order = Equipment();
        order.RegisterInitialPayment(5000m, Guid.NewGuid());
        if (status == OrderStatus.EnRoute) order.MarkEnRoute();
        if (status == OrderStatus.Installed) { order.MarkEnRoute(); order.MarkInstalled(); }
        if (status == OrderStatus.Closed) { order.MarkEnRoute(); order.MarkInstalled(); order.CloseEquipment(0m, Now); }
        if (status == OrderStatus.Pending) order = Equipment(confirmed: false);
        if (status == OrderStatus.Cancelled) order.Cancel(Now);

        Assert.Equal(open, order.IsOpen);
    }

    [Fact]
    public void An_order_that_is_already_en_route_cannot_be_cancelled()
    {
        var order = Equipment();
        order.RegisterInitialPayment(5000m, Guid.NewGuid());
        order.MarkEnRoute();

        Assert.Throws<InvalidOperationException>(() => order.Cancel(Now));
    }

    [Fact]
    public void The_payment_of_an_equipment_order_belongs_to_the_order_and_to_its_invoice()
    {
        var orderId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        var payment = Payment.CreateForOrderAndInvoice(orderId, invoiceId, 5000m, PaymentMethod.Transfer, null, Now);

        Assert.Equal((orderId, invoiceId, 5000m, PaymentMethod.Transfer), (payment.OrderId, payment.InvoiceId, payment.Amount, payment.Method));
        Assert.Throws<ArgumentException>(() => Payment.CreateForOrderAndInvoice(orderId, invoiceId, 0m, PaymentMethod.Cash, null, Now));
    }
}
