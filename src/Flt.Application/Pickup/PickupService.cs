using System.Globalization;
using System.Net;
using Flt.Application.Agenda;
using Flt.Application.Audit;
using Flt.Application.Availability;
using Flt.Application.Common;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Availability;
using Flt.Domain.Pickup;

namespace Flt.Application.Pickup;

public sealed class PickupService(IPickupStore store, IAvailabilityStore blocks, IAvailabilityService availability, IAuditService audit, IClock clock) : IPickupService
{
    private const string Entity = "PickupPoint";

    // La fecha de hoy es la de Santo Domingo, no la de UTC.
    private DateOnly Today => DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);

    // --- el cliente -----------------------------------------------------------------------------------

    public async Task<IReadOnlyList<PublicPickupPointDto>> ListAvailableAsync(CancellationToken cancellationToken)
    {
        var points = await store.ListPointsAsync(activeOnly: true, cancellationToken);
        if (points.Count == 0) return [];

        var window = AvailabilityRules.Window(Today);
        var allBlocks = await blocks.ListPickupBlocksAsync(window[0], window[^1], cancellationToken);
        var bookings = await store.ListBookingsAsync(points.Select(p => p.Id).ToList(), LocalTime.ToUtc(window[0], 0), LocalTime.ToUtc(window[^1].AddDays(1), 0), cancellationToken);

        return points
            .Where(p => FreeSlots(p, window, allBlocks.Where(b => b.PickupPointId == p.Id).ToList(), bookings.Where(b => b.PickupPointId == p.Id).ToList()).Any(day => day.Slots.Count > 0))
            .Select(p => new PublicPickupPointDto(p.Id, p.Name, p.Address, p.Latitude, p.Longitude))
            .ToList();
    }

    public async Task<PickupHoursDto> GetHoursAsync(Guid pointId, CancellationToken cancellationToken)
    {
        var point = await store.FindPointAsync(pointId, cancellationToken);
        if (point is not { IsActive: true }) throw NotFound();

        var window = AvailabilityRules.Window(Today);
        var pointBlocks = await blocks.ListAsync(Area.Electronics, window[0], window[^1], cancellationToken, point.Id);
        var bookings = await store.ListBookingsAsync([point.Id], LocalTime.ToUtc(window[0], 0), LocalTime.ToUtc(window[^1].AddDays(1), 0), cancellationToken);
        return new PickupHoursDto(point.Id, FreeSlots(point, window, pointBlocks, bookings));
    }

    /// <summary>TIE-01: las horas enteras de cada día con cupo libre. Una hora que ya empezó no se ofrece.</summary>
    private List<PickupDayDto> FreeSlots(PickupPoint point, IReadOnlyList<DateOnly> window, IReadOnlyList<AvailabilityBlock> pointBlocks, IReadOnlyList<PickupBooking> bookings)
    {
        var now = clock.UtcNow.UtcDateTime;
        var taken = bookings.Where(b => b.OccupiesAt(now)).GroupBy(b => b.StartUtc).ToDictionary(g => g.Key, g => g.Count());
        return window.Select(day =>
        {
            var starts = PickupRules.HourStarts(pointBlocks.Where(b => b.Date == day).Select(b => (b.Start, b.End)));
            var slots = starts
                .Select(minute => (Minute: minute, StartUtc: LocalTime.ToUtc(day, minute)))
                .Where(x => x.StartUtc > now && PickupRules.HasRoom(point.HourlyCapacity, taken.GetValueOrDefault(x.StartUtc)))
                .Select(x => new PickupSlotDto(Format(x.Minute), Format(x.Minute + 60)))
                .ToList();
            return new PickupDayDto(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), slots);
        }).ToList();
    }

    // --- el panel ---------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<PickupPointDto>> ListAsync(CancellationToken cancellationToken)
        => (await store.ListPointsAsync(activeOnly: false, cancellationToken)).Select(ToDto).ToList();

    public async Task<PickupPointDto> CreateAsync(SavePickupPointRequest request, CancellationToken cancellationToken)
    {
        EnsureValid(request);
        var point = PickupPoint.Create(request.Name!, request.Address!, request.HourlyCapacity!.Value, request.Latitude!.Value, request.Longitude!.Value);
        store.AddPoint(point);
        audit.Record(Entity, point.Id.ToString(), "Created", null, point.Name);
        if (request.IsActive == false)
        {
            point.Update(point.Name, point.Address, point.HourlyCapacity, false, point.Latitude!.Value, point.Longitude!.Value);
            audit.Record(Entity, point.Id.ToString(), "Deactivated", point.Name, point.Name);
        }

        await store.SaveAsync(cancellationToken);
        return ToDto(point);
    }

    public async Task<PickupPointDto> UpdateAsync(Guid id, SavePickupPointRequest request, CancellationToken cancellationToken)
    {
        var point = await store.FindPointAsync(id, cancellationToken) ?? throw NotFound();
        EnsureValid(request);

        var key = id.ToString();
        var (name, address, capacity) = (request.Name!.Trim(), request.Address!.Trim(), request.HourlyCapacity!.Value);
        var isActive = request.IsActive ?? point.IsActive;
        var (latitude, longitude) = (request.Latitude!.Value, request.Longitude!.Value);
        if (point.Name != name) audit.Record(Entity, key, "Updated.Name", point.Name, name);
        if (point.Address != address) audit.Record(Entity, key, "Updated.Address", point.Address, address);
        if (point.HourlyCapacity != capacity)
            audit.Record(Entity, key, "Updated.HourlyCapacity", point.HourlyCapacity.ToString(CultureInfo.InvariantCulture), capacity.ToString(CultureInfo.InvariantCulture));
        if (point.Latitude != latitude || point.Longitude != longitude)
            audit.Record(Entity, key, "Updated.Location", Location(point.Latitude, point.Longitude), Location(latitude, longitude));
        if (point.IsActive != isActive) audit.Record(Entity, key, isActive ? "Activated" : "Deactivated", point.Name, name);

        point.Update(name, address, capacity, isActive, latitude, longitude);
        await store.SaveAsync(cancellationToken);
        return ToDto(point);
    }

    // --- la disponibilidad de cada punto (DIS-03): la de 008, con el punto ------------------------------

    public async Task<AvailabilityDto> GetAvailabilityAsync(Guid pointId, CancellationToken cancellationToken)
    {
        await EnsureExistsAsync(pointId, cancellationToken);
        return await availability.GetAsync(Area.Electronics, cancellationToken, pointId);
    }

    public async Task<AvailabilityDto> SetDayAsync(Guid pointId, SetDayRequest request, CancellationToken cancellationToken)
    {
        await EnsureExistsAsync(pointId, cancellationToken);
        return await availability.SetDayAsync(Area.Electronics, request, cancellationToken, pointId);
    }

    public async Task<RangeResultDto> ApplyRangeAsync(Guid pointId, ApplyRangeRequest request, CancellationToken cancellationToken)
    {
        await EnsureExistsAsync(pointId, cancellationToken);
        return await availability.ApplyRangeAsync(Area.Electronics, request, cancellationToken, pointId);
    }

    // --- la recogida de una orden de tienda (025) --------------------------------------------------------

    public Task<IExclusiveScope> BeginReservationAsync(Guid pointId, CancellationToken cancellationToken) => store.BeginExclusiveAsync(pointId, cancellationToken);

    public async Task<PickupReservation> ReserveAsync(Guid pointId, string? date, string? start, Guid orderId, CancellationToken cancellationToken)
    {
        var point = await store.FindPointAsync(pointId, cancellationToken);
        if (point is not { IsActive: true }) throw NotFound();

        var bad = PickupRules.ParseSlot(date, start, out var day, out var minute);
        if (bad.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Elige el día y la hora de recogida.", new { fields = bad });

        var startUtc = LocalTime.ToUtc(day, minute);
        var now = clock.UtcNow.UtcDateTime;
        var offered = AvailabilityRules.IsInWindow(day, Today)
            && startUtc > now
            && PickupRules.HourStarts((await blocks.ListAsync(Area.Electronics, day, day, cancellationToken, pointId)).Select(b => (b.Start, b.End))).Contains(minute);
        // Lo que ya tiene esta misma orden no ocupa lugar: así se puede cambiar de hora dentro del mismo punto.
        var occupied = (await store.ListBookingsAsync([pointId], startUtc, startUtc.AddHours(1), cancellationToken))
            .Count(b => b.OccupiesAt(now) && b.OrderId != orderId);
        if (!offered || !PickupRules.HasRoom(point.HourlyCapacity, occupied))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.SlotUnavailable, "Esa hora de recogida ya no está disponible. Elige otra.");

        store.AddBooking(PickupBooking.Confirmed(pointId, startUtc, orderId, now));
        return new PickupReservation(point, startUtc);
    }

    public async Task ReleaseOrderBookingsAsync(Guid orderId, CancellationToken cancellationToken)
    {
        foreach (var booking in await store.ListOpenBookingsOfOrderAsync(orderId, cancellationToken)) booking.Release();
    }

    private async Task EnsureExistsAsync(Guid pointId, CancellationToken cancellationToken)
    {
        if (await store.FindPointAsync(pointId, cancellationToken) is null) throw NotFound();
    }

    private static void EnsureValid(SavePickupPointRequest request)
    {
        var invalid = PickupPoint.Validate(request.Name, request.Address, request.HourlyCapacity, request.Latitude, request.Longitude);
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidPickupPoint,
                $"Revisa el punto: escribe el nombre (hasta {PickupPoint.MaxNameLength} letras), la dirección (hasta {PickupPoint.MaxAddressLength}), un cupo por hora de 1 o más y la ubicación en el mapa.",
                new { fields = invalid });
    }

    private static ApiException NotFound()
        => new(HttpStatusCode.NotFound, ErrorCodes.PickupPointNotFound, "No encontramos ese punto de recogida.");

    private static PickupPointDto ToDto(PickupPoint p) => new(p.Id, p.Name, p.Address, p.HourlyCapacity, p.IsActive, p.Latitude, p.Longitude);

    private static string? Location(double? latitude, double? longitude)
        => latitude is null || longitude is null ? null : string.Create(CultureInfo.InvariantCulture, $"{latitude}, {longitude}");

    private static string Format(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
