using System.Net;
using Flt.Application.Common;
using Flt.Domain.Orders;

namespace Flt.Application.Orders;

public sealed class StoreCart(IOrderStore orders) : IStoreCart
{
    public async Task<IReadOnlyList<CartLine>> ResolveAsync(CartLineDto[]? items, CancellationToken cancellationToken)
    {
        // El mismo producto dos veces es un solo renglón con las unidades sumadas.
        var merged = (items ?? []).GroupBy(i => i.ProductId).Select(g => (ProductId: g.Key, Quantity: g.Sum(i => (long)i.Quantity))).ToList();
        if (merged.Count is 0 or > StoreOrderRules.MaxLines || merged.Any(m => m.Quantity is < 1 or > StoreOrderRules.MaxQuantityPerLine))
            throw InvalidItems("Revisa el carrito: cada producto lleva de 1 a " + StoreOrderRules.MaxQuantityPerLine + " unidades.");

        var products = (await orders.ListProductsAsync(merged.Select(m => m.ProductId).ToList(), cancellationToken)).ToDictionary(p => p.Id);
        var lines = new List<CartLine>();
        foreach (var (productId, quantity) in merged)
        {
            if (!products.TryGetValue(productId, out var product) || !product.IsPublicElectronics)
                throw InvalidItems("Uno de los productos del carrito ya no está disponible. Quítalo para continuar.");
            lines.Add(new CartLine(product, (int)quantity));
        }

        return lines;
    }

    private static ApiException InvalidItems(string message)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, message, new { fields = new[] { "items" } });
}
