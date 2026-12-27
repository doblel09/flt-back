using Flt.Domain.Orders;

namespace Flt.Application.Orders;

/// <summary>REP-08: a quién pertenece una orden. Con correo, se une SOLO por correo (nunca por teléfono); sin correo, por el teléfono (solo cifras) a un cliente que tampoco tenga correo.</summary>
internal static class CustomerMatching
{
    /// <param name="name">Ya limpio.</param>
    /// <param name="phone">Las 10 cifras que devuelve <see cref="RepairRequestRules.NormalizePhone"/>.</param>
    /// <param name="email">Sin espacios; vacío si el cliente no lo dio.</param>
    public static async Task<Customer> FindOrCreateAsync(IOrderStore orders, string name, string phone, string email, CancellationToken cancellationToken)
    {
        Customer? customer;
        if (email.Length > 0)
        {
            customer = await orders.FindCustomerByEmailAsync(email.ToLowerInvariant(), cancellationToken);
            if (customer is not null)
            {
                customer.Update(name, phone, email);
                return customer;
            }

            // Un correo nunca se guarda en un cliente encontrado solo por teléfono: quien conozca un teléfono ajeno recibiría sus correos.
        }
        else
        {
            customer = await orders.FindCustomerByPhoneAsync(phone, cancellationToken);
            // Solo se reutiliza un cliente sin correo: a uno con correo no se le cambia el nombre ni se le avisa por una orden hecha sin correo.
            if (customer is not null && !customer.HasEmail)
            {
                customer.UpdateContact(name, phone);
                return customer;
            }
        }

        customer = Customer.Create(name, phone, email);
        orders.AddCustomer(customer);
        return customer;
    }
}
