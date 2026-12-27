using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

/// <summary>Las reglas de SEG-07 y SEG-08, sin base de datos.</summary>
public class DataErasureTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static Order NewOrder() => Order.CreateRepair(Guid.NewGuid(), 7, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", "Casa azul", 18.4, -69.8,
        8.4m, 1000m, 420m, 1420m, PaymentMethod.Cash, "1", "codigo", Now);

    private static Order Closed()
    {
        var o = NewOrder();
        o.Confirm();
        o.Evaluate();
        o.Close(true, Now.AddDays(1));
        return o;
    }

    [Fact]
    public void Closing_and_cancelling_record_the_date_the_sixty_days_count_from()
    {
        var cancelled = NewOrder();
        Assert.Null(cancelled.ClosedAtUtc);
        cancelled.Cancel(Now.AddHours(2));
        Assert.Equal(Now.AddHours(2), cancelled.ClosedAtUtc);
        Assert.Equal(Now.AddDays(1), Closed().ClosedAtUtc);
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(61, true)]
    public void SEG_08_it_is_due_at_exactly_sixty_days(int days, bool due)
        => Assert.Equal(due, DataErasure.IsDueForAutomaticErasure(OrderStatus.Closed, Now, null, Now.AddDays(days)));

    [Fact]
    public void SEG_08_one_second_short_of_sixty_days_is_not_due()
        => Assert.False(DataErasure.IsDueForAutomaticErasure(OrderStatus.Cancelled, Now, null, Now.AddDays(60).AddSeconds(-1)));

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Confirmed)]
    [InlineData(OrderStatus.Evaluated)]
    public void SEG_08_an_open_order_is_never_due(OrderStatus status)
        => Assert.False(DataErasure.IsDueForAutomaticErasure(status, Now, null, Now.AddDays(500)));

    [Fact]
    public void SEG_08_an_order_without_a_close_date_or_already_erased_is_not_due()
    {
        Assert.False(DataErasure.IsDueForAutomaticErasure(OrderStatus.Closed, null, null, Now.AddDays(500)));
        Assert.False(DataErasure.IsDueForAutomaticErasure(OrderStatus.Closed, Now, Now.AddDays(60), Now.AddDays(90)));
    }

    [Fact]
    public void SEG_07_erasing_clears_the_place_and_keeps_the_money()
    {
        var o = Closed();
        o.EraseData(Now.AddDays(5));

        Assert.Equal("", o.Address);
        Assert.Equal("", o.City);
        Assert.Null(o.Reference);
        Assert.Equal(0, o.Latitude);
        Assert.Equal(0, o.Longitude);
        Assert.Equal(Now.AddDays(5), o.DataErasedAtUtc);
        Assert.Equal(1420m, o.Total);
        Assert.Equal(7, o.Number);
        Assert.Equal(OrderStatus.Closed, o.Status);
    }

    [Fact]
    public void SEG_07_erasing_twice_keeps_the_first_date()
    {
        var o = Closed();
        o.EraseData(Now.AddDays(5));
        o.EraseData(Now.AddDays(9));
        Assert.Equal(Now.AddDays(5), o.DataErasedAtUtc);
    }

    [Fact]
    public void SEG_07_an_open_order_cannot_be_erased()
    {
        var o = NewOrder();
        Assert.Throws<InvalidOperationException>(() => o.EraseData(Now));
        Assert.Null(o.DataErasedAtUtc);
        Assert.Equal("Calle 1", o.Address);
    }

    [Fact]
    public void SEG_07_the_customer_is_anonymized_with_a_unique_email_that_does_not_reveal_the_original()
    {
        var a = Customer.Create("Ana Pérez", "8095550100", "Ana@Correo.com");
        var b = Customer.Create("Luis Gómez", "8095550101", "luis@correo.com");
        a.Anonymize();
        b.Anonymize();

        Assert.Equal(DataErasure.ErasedName, a.Name);
        Assert.Equal("", a.Phone);
        Assert.DoesNotContain("ana", a.Email, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("correo.com", a.Email);
        Assert.Equal(a.Email, a.NormalizedEmail);
        Assert.NotEqual(a.NormalizedEmail, b.NormalizedEmail);
    }

    [Fact]
    public void REP_08_a_customer_without_email_is_anonymized_and_leaves_no_phone_behind()
    {
        var customer = Customer.Create("Ana Pérez", "8095550100", "");
        Assert.False(customer.HasEmail);
        Assert.Equal("8095550100", customer.NormalizedPhone);

        customer.Anonymize();

        Assert.Equal(DataErasure.ErasedName, customer.Name);
        Assert.Equal("", customer.Phone);
        Assert.Equal("", customer.NormalizedPhone);
        Assert.DoesNotContain("8095550100", customer.Email + customer.NormalizedEmail);
    }

    [Fact]
    public void REP_08_a_customer_keeps_the_saved_email_when_the_contact_is_updated()
    {
        var withEmail = Customer.Create("Ana", "809-555-0100", "Ana@correo.com");
        withEmail.UpdateContact("Ana M.", "8095550100");
        Assert.Equal(("Ana M.", "Ana@correo.com", "ana@correo.com"), (withEmail.Name, withEmail.Email, withEmail.NormalizedEmail));

        // Un cliente sin correo sigue sin él: el correo solo se guarda al crear o al unir por correo.
        var without = Customer.Create("Luis", "8095550101", "");
        without.UpdateContact("Luis G.", "8095550101");
        Assert.Equal(("", ""), (without.Email, without.NormalizedEmail));
    }

    [Fact]
    public void SEG_07_the_free_text_and_the_visit_point_are_cleared()
    {
        var repair = RepairRequest.Create(Guid.NewGuid(), null, "Kocom", "KS-100", [RepairSymptom.NoRing], "Suena raro desde que se mojó", PropertyType.House);
        repair.EraseFreeText();
        Assert.Null(repair.Description);
        Assert.Equal("Kocom", repair.BrandName);

        var appointment = Appointment.Create(Area.Intercom, Now, Now.AddHours(1), 18.48, -69.83, null, Now, Guid.NewGuid());
        appointment.EraseLocation();
        Assert.Equal(0, appointment.Latitude);
        Assert.Equal(0, appointment.Longitude);
        Assert.Equal(Now, appointment.StartUtc);
    }

    [Fact]
    public void SEG_07_the_rejection_reason_free_text_is_cleared()
    {
        var appointment = Appointment.Create(Area.Intercom, Now, Now.AddHours(1), 18.48, -69.83, null, Now, Guid.NewGuid());
        appointment.Reject("El cliente Juan Pérez no contestó");
        appointment.EraseLocation();
        Assert.Null(appointment.RejectionReason);
        Assert.Equal(AppointmentStatus.Rejected, appointment.Status);
    }
}
