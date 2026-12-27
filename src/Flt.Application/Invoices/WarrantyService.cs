using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Domain.Invoices;

namespace Flt.Application.Invoices;

public sealed class WarrantyService(IWarrantyStore store, IAuditService audit) : IWarrantyService
{
    private const string Entity = "Warranty";

    private static readonly InvoiceType[] Order = [InvoiceType.Repair, InvoiceType.NewEquipment, InvoiceType.Electronics];

    public async Task<IReadOnlyList<WarrantyDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await store.ListAsync(cancellationToken);
        await store.SaveAsync(cancellationToken); // por si es la primera vez y se acaban de crear
        return ToDtos(all);
    }

    public async Task<IReadOnlyList<WarrantyDto>> UpdateAsync(UpdateWarrantiesRequest request, CancellationToken cancellationToken)
    {
        if (request.Warranties is null)
            throw Invalid("warranties");

        var all = await store.ListAsync(cancellationToken);
        var changes = new List<(Warranty Warranty, UpdateWarrantyRequest Request)>();
        var invalid = new List<string>();
        foreach (var item in request.Warranties)
        {
            if (!Enum.TryParse<InvoiceType>(item.Type, true, out var type) || !Enum.IsDefined(type) || changes.Any(c => c.Warranty.Type == type))
            {
                invalid.Add("type");
                continue;
            }

            invalid.AddRange(Warranty.Validate(type, item.Days, item.UsedDays, item.Coverage, item.Exclusions));
            changes.Add((all.Single(w => w.Type == type), item));
        }

        if (invalid.Count > 0) throw Invalid(invalid.Distinct().ToArray());

        foreach (var (warranty, item) in changes)
        {
            var id = warranty.Id.ToString();
            var before = (warranty.Days, warranty.UsedDays, warranty.Coverage, warranty.Exclusions);
            warranty.Update(item.Days, item.UsedDays, item.Coverage, item.Exclusions);
            Changed("Days", before.Days?.ToString(), warranty.Days?.ToString(), id);
            Changed("UsedDays", before.UsedDays?.ToString(), warranty.UsedDays?.ToString(), id);
            Changed("Coverage", before.Coverage, warranty.Coverage, id);
            Changed("Exclusions", before.Exclusions, warranty.Exclusions, id);
        }

        await store.SaveAsync(cancellationToken);
        return ToDtos(all);
    }

    // Una línea del historial por cada dato que cambió (SEG-03).
    private void Changed(string field, string? oldValue, string? newValue, string id)
    {
        if (oldValue != newValue) audit.Record(Entity, id, $"Updated.{field}", oldValue, newValue);
    }

    private static IReadOnlyList<WarrantyDto> ToDtos(IReadOnlyList<Warranty> all)
        => Order.Select(type => all.Single(w => w.Type == type)).Select(w => new WarrantyDto(w.Type.ToString(), w.Title, w.Days, w.UsedDays, w.Coverage, w.Exclusions, w.IsConfigured)).ToList();

    private static ApiException Invalid(params string[] fields)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidWarranty,
            "Revisa la garantía: los días van de 0 a 3,650 y la cobertura y las exclusiones, hasta 1,000 letras.", new { fields });
}
