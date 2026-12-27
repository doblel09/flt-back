using Flt.Domain.Catalog;

namespace Flt.Domain.Invoices;

/// <summary>FAC-02: una factura no mezcla tipos. Qué producto del catálogo entra en qué tipo de factura.</summary>
public static class InvoiceProductRules
{
    /// <summary>El área que atiende cada tipo de factura.</summary>
    public static Area AreaOf(InvoiceType type) => type == InvoiceType.Electronics ? Area.Electronics : Area.Intercom;

    /// <summary>
    /// Reparación acepta repuestos; equipos nuevos, los equipos de intercomunicación (videoporteros, audio y control de acceso);
    /// electrónicos, los productos del área de electrónicos. Un producto inactivo nunca entra.
    /// </summary>
    public static bool Accepts(InvoiceType type, Product product)
    {
        if (!product.IsActive || product.Area != AreaOf(type)) return false;
        return type switch
        {
            InvoiceType.Repair => product.Category == ProductCategory.SparePart,
            InvoiceType.NewEquipment => product.Category is ProductCategory.VideoIntercom or ProductCategory.AudioIntercom or ProductCategory.AccessControl,
            _ => true,
        };
    }
}
