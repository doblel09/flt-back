using System.Globalization;
using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Domain.Settings;

namespace Flt.Application.Settings;

public sealed class RatesService(ISettingsStore store, IAuditService audit) : IRatesService
{
    private const string Entity = "ServiceRates";

    public async Task<RatesDto> GetAsync(CancellationToken cancellationToken)
    {
        var rates = await store.GetRatesAsync(cancellationToken);
        await store.SaveAsync(cancellationToken); // por si es la primera vez y el registro se acaba de crear
        return ToDto(rates);
    }

    public async Task<RatesDto> UpdateAsync(UpdateRatesRequest request, CancellationToken cancellationToken)
    {
        var rates = await store.GetRatesAsync(cancellationToken);
        var (baseFee, perKm, coverage, buffer) = (request.BaseFee!.Value, request.PerKmFee!.Value, request.CoverageKm!.Value, request.BufferMinutes!.Value);

        var invalid = ServiceRates.Validate(baseFee, perKm, coverage, buffer, request.StartLatitude, request.StartLongitude);
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRates,
                "Revisa las tarifas y el punto de partida: las tarifas van de 0 en adelante y las coordenadas deben ser válidas.", new { fields = invalid });

        var id = rates.Id.ToString();
        Changed("BaseFee", Money(rates.BaseFee), Money(baseFee), id);
        Changed("PerKmFee", Money(rates.PerKmFee), Money(perKm), id);
        Changed("CoverageKm", rates.CoverageKm.ToString(CultureInfo.InvariantCulture), coverage.ToString(CultureInfo.InvariantCulture), id);
        Changed("BufferMinutes", rates.BufferMinutes.ToString(CultureInfo.InvariantCulture), buffer.ToString(CultureInfo.InvariantCulture), id);
        Changed("StartPoint", Point(rates.StartLatitude, rates.StartLongitude), Point(request.StartLatitude, request.StartLongitude), id);

        rates.Update(baseFee, perKm, coverage, buffer, request.StartLatitude, request.StartLongitude);
        await store.SaveAsync(cancellationToken);
        return ToDto(rates);
    }

    // Una línea del historial por cada dato que cambió: quién, cuál, valor anterior y valor nuevo.
    private void Changed(string field, string? oldValue, string? newValue, string id)
    {
        if (oldValue != newValue) audit.Record(Entity, id, $"Updated.{field}", oldValue, newValue);
    }

    private static string Money(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);

    private static string? Point(double? latitude, double? longitude)
        => latitude is { } lat && longitude is { } lng
            ? string.Create(CultureInfo.InvariantCulture, $"{lat:F6},{lng:F6}")
            : null;

    private static RatesDto ToDto(ServiceRates r)
        => new(r.BaseFee, r.PerKmFee, r.CoverageKm, r.BufferMinutes, r.StartLatitude, r.StartLongitude, r.HasStartPoint);
}
