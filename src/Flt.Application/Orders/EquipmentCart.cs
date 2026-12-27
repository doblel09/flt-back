using System.Net;
using Flt.Application.Common;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;

namespace Flt.Application.Orders;

/// <summary>Un equipo del carrito ya revisado contra el catálogo: lo que el servidor sabe de él.</summary>
public sealed record CartLine(Product Product, int Quantity)
{
    public CartLineFacts Facts => new(Quantity, Product.Price, Product.InstallMinutes);
}

public interface IEquipmentCart
{
    /// <summary>
    /// EQU-02: revisa el carrito contra el catálogo público. Solo equipos activos de intercomunicación (nunca electrónicos ni repuestos),
    /// de 1 a 10 unidades cada uno y con minutos de instalación. No mira la existencia: eso lo hace quien crea la orden.
    /// </summary>
    Task<IReadOnlyList<CartLine>> ResolveAsync(CartLineDto[]? items, CancellationToken cancellationToken);
}

public sealed class EquipmentCart(IOrderStore orders) : IEquipmentCart
{
    public async Task<IReadOnlyList<CartLine>> ResolveAsync(CartLineDto[]? items, CancellationToken cancellationToken)
    {
        // El mismo equipo dos veces es un solo renglón con las unidades sumadas.
        var merged = (items ?? []).GroupBy(i => i.ProductId).Select(g => (ProductId: g.Key, Quantity: g.Sum(i => (long)i.Quantity))).ToList();
        if (merged.Count is 0 or > EquipmentOrderRules.MaxLines || merged.Any(m => m.Quantity is < 1 or > EquipmentOrderRules.MaxQuantityPerLine))
            throw InvalidItems("Revisa el carrito: cada equipo lleva de 1 a " + EquipmentOrderRules.MaxQuantityPerLine + " unidades.");

        var products = (await orders.ListProductsAsync(merged.Select(m => m.ProductId).ToList(), cancellationToken)).ToDictionary(p => p.Id);
        var lines = new List<CartLine>();
        foreach (var (productId, quantity) in merged)
        {
            if (!products.TryGetValue(productId, out var product) || !product.IsPublicIntercom)
                throw InvalidItems("Uno de los equipos del carrito ya no está disponible. Quítalo para continuar.");
            lines.Add(new CartLine(product, (int)quantity));
        }

        // Sin minutos de instalación no hay duración que apartar y no se inventa una.
        if (lines.FirstOrDefault(l => l.Product.InstallMinutes <= 0) is { } without)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.ProductWithoutInstallation,
                $"{without.Product.Name} no se puede ordenar en línea porque su instalación se coordina aparte. Escríbenos por WhatsApp.",
                new { productId = without.Product.Id, name = without.Product.Name });

        return lines;
    }

    private static ApiException InvalidItems(string message)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, message, new { fields = new[] { "items" } });
}
