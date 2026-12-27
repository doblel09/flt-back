using System.Globalization;
using System.Net;
using System.Text.Json;
using Flt.Application.Audit;
using Flt.Application.Auth;
using Flt.Application.Availability;
using Flt.Application.Common;
using Flt.Application.Files;
using Flt.Application.Orders;
using Flt.Application.Passwords;
using Flt.Application.Pickup;
using Flt.Application.Settings;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Drafts;
using Flt.Domain.Files;
using Flt.Domain.Notices;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Drafts;

public sealed class OrderDraftService(
    IOrderDraftStore drafts, IEquipmentCart equipmentCart, IStoreCart storeCart, ISettingsStore settings, IAvailabilityStore availability, IPickupStore pickup,
    IFileStore files, IFileStorage storage, IOrderStore orders, IRepairService repairs, IEquipmentOrderService equipment, IStoreOrderService store,
    IAuditService audit, IClock clock, WebOptions web, AuthOptions auth, DraftOptions options, ILogger<OrderDraftService> logger) : IOrderDraftService
{
    private const string Entity = "OrderDraft";
    private const string FieldsMessage = "Revisa los campos marcados.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateOnly Today => DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);

    private byte[] CodeKey => OrderDraft.DeriveCodeKey(auth.SigningKey ?? "");

    public string ConversationRef(string conversationId) => OrderDraft.ConversationRef(CodeKey, conversationId);

    // --- el chatbot crea --------------------------------------------------------------------------------

    public async Task<DraftCreatedDto> CreateRepairAsync(DraftCaller caller, CreateRepairDraftRequest request, CancellationToken cancellationToken)
    {
        RejectExtraFields(request);
        if (await FindExistingAsync(caller, request, DraftType.Repair, cancellationToken) is { } same) return same;

        var invalid = new List<string>();
        var symptoms = new List<string>();
        foreach (var name in request.Symptoms ?? [])
        {
            if (Enum.TryParse<RepairSymptom>(name, true, out var symptom) && Enum.IsDefined(symptom)) symptoms.Add(symptom.ToString());
            else invalid.Add("symptoms");
        }

        symptoms = symptoms.Distinct().ToList();
        if (symptoms.Count == 0) invalid.Add("symptoms");
        var description = RepairRequestRules.Clean(request.Description);
        if (description.Length > RepairRequestRules.MaxDescriptionLength) invalid.Add("description");
        if (symptoms.Contains(nameof(RepairSymptom.Other)) && description.Length == 0) invalid.Add("description");
        var model = RepairRequestRules.Clean(request.Model);
        if (model.Length > RepairRequestRules.MaxModelLength) invalid.Add("model");
        if (request.ApartmentCount is < 1 or > RepairRequestRules.MaxApartmentCount) invalid.Add("apartmentCount");
        var propertyType = ParsePropertyType(request.PropertyType, invalid);

        string brandName;
        if (request.BrandId is { } brandId)
        {
            var brand = await settings.FindBrandAsync(brandId, cancellationToken);
            if (brand is null || !brand.IsActive) invalid.Add("brandId");
            brandName = brand?.Name ?? "";
        }
        else
        {
            brandName = RepairRequestRules.Clean(request.OtherBrand);
            if (brandName.Length is 0 or > Domain.Settings.Brand.MaxNameLength) invalid.Add("otherBrand");
        }

        if ((request.FileIds?.Length ?? 0) > OrderDraft.MaxPhotos) invalid.Add("fileIds");
        RejectPersonalText(description, model, brandName);
        if (invalid.Count > 0) throw InvalidFields(invalid);

        var requestedDate = await ValidateDayAsync(request.RequestedDate, Area.Intercom, null, cancellationToken);
        var content = new DraftContent(request.BrandId, brandName, model.Length == 0 ? null : model, symptoms.ToArray(), description.Length == 0 ? null : description, null, null, request.ApartmentCount, propertyType);
        return await SaveNewAsync(caller, request, DraftType.Repair, content, requestedDate, (request.FileIds ?? []).Distinct().ToArray(), cancellationToken);
    }

    public async Task<DraftCreatedDto> CreateInstallationAsync(DraftCaller caller, CreateInstallationDraftRequest request, CancellationToken cancellationToken)
    {
        RejectExtraFields(request);
        if (await FindExistingAsync(caller, request, DraftType.Installation, cancellationToken) is { } same) return same;

        // BOR-02: solo equipos activos de intercomunicación (nunca repuestos ni electrónicos), con las cantidades de la web.
        var invalid = new List<string>();
        var propertyType = ParsePropertyType(request.PropertyType, invalid);
        if (invalid.Count > 0) throw InvalidFields(invalid);
        var lines = await equipmentCart.ResolveAsync(request.Items, cancellationToken);
        EnsureStock(lines);
        var requestedDate = await ValidateDayAsync(request.RequestedDate, Area.Intercom, null, cancellationToken);
        var content = new DraftContent(null, null, null, null, null, ToItems(lines), null, null, propertyType);
        return await SaveNewAsync(caller, request, DraftType.Installation, content, requestedDate, [], cancellationToken);
    }

    public async Task<DraftCreatedDto> CreateElectronicsAsync(DraftCaller caller, CreateElectronicsDraftRequest request, CancellationToken cancellationToken)
    {
        RejectExtraFields(request);
        if (await FindExistingAsync(caller, request, DraftType.Electronics, cancellationToken) is { } same) return same;

        if (request.PickupPointId is not { } pointId) throw InvalidFields(["pickupPointId"]);
        var point = await pickup.FindPointAsync(pointId, cancellationToken);
        if (point is not { IsActive: true })
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.PickupPointNotFound, "Ese punto de recogida no existe o no está disponible.", new { fields = new[] { "pickupPointId" } });

        var lines = await storeCart.ResolveAsync(request.Items, cancellationToken);
        EnsureStock(lines);
        var requestedDate = await ValidateDayAsync(request.RequestedDate, Area.Electronics, pointId, cancellationToken);
        var content = new DraftContent(null, null, null, null, null, ToItems(lines), pointId);
        return await SaveNewAsync(caller, request, DraftType.Electronics, content, requestedDate, [], cancellationToken);
    }

    /// <summary>028.8: solo los nombres House, Apartment o Building (sin importar mayúsculas); un número u otro texto no vale. Devuelve la forma canónica.</summary>
    private static string? ParsePropertyType(string? text, List<string> invalid)
    {
        if (text is null) return null;
        var name = Enum.GetNames<PropertyType>().FirstOrDefault(n => n.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null) invalid.Add("propertyType");
        return name;
    }

    /// <summary>BOR-01: cualquier campo que el borrador no declara se rechaza con su nombre; los datos personales, con su propio código.</summary>
    private static void RejectExtraFields(CreateDraftRequest request)
    {
        var extra = request.Extra?.Keys.ToArray() ?? [];
        var personal = extra.Where(DraftPersonalFields.IsPersonal).ToArray();
        if (personal.Length > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DraftPersonalData,
                "El borrador no lleva datos personales: el cliente los escribe en el enlace. Quita " + string.Join(", ", personal.Select(p => $"«{p}»")) + ".", new { fields = personal });
        if (extra.Length > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DraftFieldNotAllowed,
                "El borrador no acepta " + string.Join(", ", extra.Select(p => $"«{p}»")) + ": el precio, el cobro, el estado y las horas los calcula el servidor al completar.", new { fields = extra });

        if (!OrderDraft.IsValidIdempotencyKey(request.IdempotencyKey))
            throw InvalidFields(["idempotencyKey"]);
    }

    /// <summary>Un nombre, teléfono o correo escrito en un texto libre tampoco se guarda (BOR-01).</summary>
    private static void RejectPersonalText(params string[] texts)
    {
        if (texts.Any(DraftPersonalFields.LooksLikePersonalData))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DraftPersonalData,
                "El borrador no lleva datos personales (teléfonos ni correos): el cliente los escribe en el enlace. Quítalos del texto.", new { fields = new[] { "description" } });
    }

    /// <summary>BOR-03: la misma clave de creación devuelve el mismo borrador y el mismo enlace.</summary>
    private async Task<DraftCreatedDto?> FindExistingAsync(DraftCaller caller, CreateDraftRequest request, DraftType type, CancellationToken cancellationToken)
    {
        if (!OrderDraft.IsValidIdempotencyKey(request.IdempotencyKey)) throw InvalidFields(["idempotencyKey"]);
        var existing = await drafts.FindByIdempotencyAsync(caller.ApiKeyId, request.IdempotencyKey!, cancellationToken);
        return existing is null ? null : ReplayOf(existing, type, caller);
    }

    private DraftCreatedDto ReplayOf(OrderDraft existing, DraftType type, DraftCaller caller)
    {
        if (existing.Type != type)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.DraftKeyReused, "Ese código de creación ya se usó para otro tipo de borrador. Usa un código nuevo.");
        // El enlace es privado de esa conversación: otra, aunque repita el código, no lo recibe.
        if (existing.ConversationId != caller.ConversationId)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.DraftKeyReused, "Ese código de creación ya se usó en otra conversación. Usa un código nuevo.");
        // Si la clave de firma cambió, el código que se calcula ya no es el del borrador: ese enlace no abriría. Mejor avisar que entregar un enlace muerto.
        if (OrderDraft.ComputeHash(OrderDraft.ComputeCode(CodeKey, existing.Id)) != existing.TokenHash)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.DraftKeyReused, "Ese borrador ya no puede reenviarse. Usa un código de creación nuevo.");
        return ToCreatedDto(existing);
    }

    private async Task<DraftCreatedDto> SaveNewAsync(
        DraftCaller caller, CreateDraftRequest request, DraftType type, DraftContent content, DateOnly? requestedDate, Guid[] fileIds, CancellationToken cancellationToken)
    {
        await using var scope = await drafts.BeginExclusiveAsync(caller.ApiKeyId, caller.ConversationId, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;

        // Otro reintento a la vez ya lo creó: se devuelve ese.
        if (await drafts.FindByIdempotencyAsync(caller.ApiKeyId, request.IdempotencyKey!, cancellationToken) is { } existing) return ReplayOf(existing, type, caller);

        if (await drafts.CountOpenAsync(caller.ApiKeyId, caller.ConversationId, now, cancellationToken) >= options.MaxOpenPerConversation)
            throw new ApiException(HttpStatusCode.TooManyRequests, ErrorCodes.DraftLimitReached,
                $"Esta conversación ya tiene {options.MaxOpenPerConversation} borradores abiertos. Entrega los enlaces que ya creaste o espera a que venzan.");

        var id = Guid.NewGuid();
        var photos = await ResolvePhotosAsync(caller, fileIds, cancellationToken);
        var draft = OrderDraft.Create(
            id, type, JsonSerializer.Serialize(content, Json), OrderDraft.ComputeCode(CodeKey, id), request.IdempotencyKey!, caller.ApiKeyId, caller.ConversationId,
            requestedDate, now, options.Lifetime);
        // Con el borrador abierto la foto ya no es huérfana: la limpieza de 24 horas no la borra.
        for (var i = 0; i < photos.Count; i++) photos[i].LinkTo(OrderDraft.FileOwnerKind, id, i);
        drafts.Add(draft);

        try
        {
            await drafts.SaveAsync(cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.DraftKeyReused, "No se pudo crear el borrador. Intenta de nuevo con el mismo código.");
        }

        await scope.CommitAsync(cancellationToken);
        return ToCreatedDto(draft);
    }

    /// <summary>BOR-02: solo fotos de esta conversación, subidas con la clave del chatbot y que no estén ya en otro lado.</summary>
    private async Task<List<StoredFile>> ResolvePhotosAsync(DraftCaller caller, Guid[] ids, CancellationToken cancellationToken)
    {
        if (ids.Length == 0) return [];
        var found = await files.ListByIdsAsync(ids, cancellationToken);
        if (found.Count != ids.Length || found.Any(f => f.Purpose != FilePurpose.CustomerPhoto || f.IsLinked || !f.IsUploadedBy(caller.ApiKeyId, caller.ConversationId)))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DraftInvalidPhotos,
                "Una de las fotos no existe, ya se usó o no la subió esta conversación. Súbela de nuevo con las fotos del chatbot (POST /v1/bot/files).", new { fields = new[] { "fileIds" } });
        return ids.Select(id => found.Single(f => f.Id == id)).ToList();
    }

    /// <summary>BOR-11: el día preferido está entre los próximos 14 y tiene bloques publicados. Es solo un día: no aparta nada.</summary>
    private async Task<DateOnly?> ValidateDayAsync(string? text, Area area, Guid? pointId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var valid = DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    && AvailabilityRules.IsInWindow(day, Today)
                    && (await availability.ListAsync(area, day, day, cancellationToken, pointId)).Count > 0;
        if (!valid)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DraftInvalidDay,
                $"Ese día no está disponible: elige uno de los próximos {AvailabilityRules.WindowDays} días con horas publicadas, con formato «2026-03-11».", new { fields = new[] { "requestedDate" } });
        return day;
    }

    private static void EnsureStock(IReadOnlyList<CartLine> lines)
    {
        var short1 = lines.Where(l => l.Quantity > l.Product.Stock).Select(l => new StockShortageDto(l.Product.Id, l.Product.Name, Math.Max(l.Product.Stock, 0))).ToList();
        if (short1.Count == 0) return;
        var text = string.Join("; ", short1.Select(s => s.Available == 0 ? $"{s.Name}: agotado" : $"{s.Name}: quedan {s.Available}"));
        throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InsufficientStock, $"No hay existencia suficiente. {text}.", new { lines = short1 });
    }

    private static CartLineDto[] ToItems(IReadOnlyList<CartLine> lines) => lines.Select(l => new CartLineDto(l.Product.Id, l.Quantity)).ToArray();

    private DraftCreatedDto ToCreatedDto(OrderDraft draft) => new(
        draft.Id, draft.Type.ToString(), $"{web.Root}/completar/{OrderDraft.ComputeCode(CodeKey, draft.Id)}", DateTime.SpecifyKind(draft.ExpiresAtUtc, DateTimeKind.Utc),
        draft.RequestedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static ApiException InvalidFields(IEnumerable<string> fields)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, FieldsMessage, new { fields = fields.Distinct().ToArray() });

    // --- el cliente abre el enlace ----------------------------------------------------------------------

    public async Task<PublicDraftDto> GetPublicAsync(string code, CancellationToken cancellationToken)
    {
        var draft = await FindByCodeAsync(code, cancellationToken);
        if (draft is null || !draft.IsUsableAt(clock.UtcNow.UtcDateTime)) throw LinkInvalid();

        var content = ReadContent(draft);
        var photoCount = draft.Type == DraftType.Repair ? (await files.ListByOwnerAsync(OrderDraft.FileOwnerKind, draft.Id, cancellationToken)).Count : 0;
        DraftRepairDto? repair = draft.Type == DraftType.Repair
            ? new DraftRepairDto(content.BrandName ?? "", content.Model, content.Symptoms ?? [], content.Description, photoCount, content.ApartmentCount)
            : null;

        IReadOnlyList<DraftLineDto>? lines = null;
        if (content.Items is { Length: > 0 })
        {
            var products = (await orders.ListProductsAsync(content.Items.Select(i => i.ProductId).ToList(), cancellationToken)).ToDictionary(p => p.Id);
            // Los precios del equipo se muestran de hoy; nunca el de la visita (se calcula con la dirección).
            lines = content.Items.Select(i => products.TryGetValue(i.ProductId, out var p)
                ? new DraftLineDto(i.ProductId, p.Name, i.Quantity, p.Price, p.IsActive)
                : new DraftLineDto(i.ProductId, "Producto que ya no está disponible", i.Quantity, null, false)).ToList();
        }

        DraftPickupPointDto? point = null;
        if (content.PickupPointId is { } pointId && await pickup.FindPointAsync(pointId, cancellationToken) is { } found)
            point = new DraftPickupPointDto(found.Id, found.Name, found.Address);

        return new PublicDraftDto(
            draft.Type.ToString(), DateTime.SpecifyKind(draft.ExpiresAtUtc, DateTimeKind.Utc), draft.RequestedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), repair, lines, point, content.PropertyType);
    }

    // --- el cliente completa ----------------------------------------------------------------------------

    public async Task<DraftCompletedDto> CompleteAsync(string code, CompleteDraftRequest request, CancellationToken cancellationToken)
    {
        var peek = await FindByCodeAsync(code, cancellationToken) ?? throw LinkInvalid();

        // BOR-05: dos envíos del mismo borrador se turnan; el segundo ve la orden del primero y la devuelve.
        await using var gate = await drafts.LockCompletionAsync(peek.Id, cancellationToken);
        var draft = await drafts.FindForUpdateAsync(peek.Id, cancellationToken) ?? throw LinkInvalid();

        if (await drafts.FindOrderByDraftAsync(draft.Id, cancellationToken) is { } already)
        {
            // Si el envío anterior se cayó entre crear la orden y marcar el borrador, se termina de marcar ahora.
            if (draft.Status == DraftStatus.Open)
            {
                draft.Complete(already.Id, clock.UtcNow.UtcDateTime);
                await AddNoticeAsync(draft, already, cancellationToken); // 028.6: si la caída fue antes del aviso, nace ahora; uno completado de antes no recibe uno
                await drafts.SaveAsync(cancellationToken);
            }

            return ToCompleted(already);
        }

        var now = clock.UtcNow.UtcDateTime;
        if (!draft.IsUsableAt(now)) throw LinkInvalid();

        var content = ReadContent(draft);
        DraftCompletedDto completed;
        switch (draft.Type)
        {
            case DraftType.Repair:
            {
                // Las fotos del borrador pasan a la orden: se sueltan en memoria y el servicio las vincula a la orden en el mismo guardado.
                var photos = await files.ListByOwnerAsync(OrderDraft.FileOwnerKind, draft.Id, cancellationToken);
                foreach (var photo in photos) photo.Unlink();
                var created = await repairs.CreateAsync(new CreateRepairRequest(
                    content.BrandId, content.BrandId is null ? content.BrandName : null, content.Model, content.Symptoms, content.Description, request.PropertyType,
                    request.Address, request.City, request.Reference, request.Latitude, request.Longitude, request.HoldId,
                    request.Name, request.Phone, request.Email, request.PaymentMethod, request.AcceptedTerms, photos.Select(p => p.Id).ToArray(), request.ApartmentCount),
                    OrderChannel.Chatbot, cancellationToken, draft.Id);
                completed = new DraftCompletedDto(created.Id, created.Number, created.Status, created.TrackingCode, created.Total);
                break;
            }

            case DraftType.Installation:
            {
                var created = await equipment.CreateAsync(new CreateEquipmentOrderRequest(
                    request.Address, request.City, request.Reference, request.Latitude, request.Longitude, request.HoldId,
                    request.Name, request.Phone, request.Email, request.PaymentMethod, request.AcceptedTerms, content.Items),
                    OrderChannel.Chatbot, cancellationToken, draft.Id);
                completed = new DraftCompletedDto(created.Id, created.Number, created.Status, created.TrackingCode, created.Total);
                break;
            }

            default:
            {
                var created = await store.CreateAsync(new CreateStoreOrderRequest(
                    content.PickupPointId, request.Date, request.Start, request.Name, request.Phone, request.Email, request.PaymentMethod, request.AcceptedTerms, content.Items),
                    OrderChannel.Chatbot, cancellationToken, draft.Id);
                completed = new DraftCompletedDto(created.Id, created.Number, created.Status, created.TrackingCode, created.Total);
                break;
            }
        }

        // La orden ya existe y guarda su borrador (único): si esto falla, el reenvío la encuentra y termina de marcarlo.
        draft.Complete(completed.OrderId, clock.UtcNow.UtcDateTime);
        if (await drafts.FindOrderByDraftAsync(draft.Id, cancellationToken) is { } createdOrder) await AddNoticeAsync(draft, createdOrder, cancellationToken);
        await drafts.SaveAsync(cancellationToken);
        return completed;
    }

    /// <summary>
    /// 028.6, AVI-01: el aviso de «orden completada» se guarda en el mismo guardado que marca el borrador (y bajo el mismo candado): una orden, un aviso. Sin datos personales (AVI-03).
    /// El envío lo hace después la tarea de fondo; aquí no se llama a nadie.
    /// </summary>
    private async Task AddNoticeAsync(OrderDraft draft, Order order, CancellationToken cancellationToken)
    {
        if (await drafts.HasNoticeAsync(order.Id, cancellationToken)) return;

        // La hora de la cita (visita o instalación) o, en electrónicos, la de recogida. Sin cita (distancia sin medir), vacía.
        var appointmentStart = order.IsStore ? order.PickupAtUtc : (await orders.FindAppointmentAsync(order.Id, cancellationToken))?.StartUtc;
        var noticeId = Guid.NewGuid();
        var payload = NoticePayload.Build(noticeId, draft.Id, RepairRequestRules.FormatNumber(order.Number), order.TrackingCode, draft.Type.ToString(), appointmentStart, order.Total, order.CreatedAtUtc);
        drafts.AddNotice(OrderNotice.Create(noticeId, order.Id, draft.Id, payload, clock.UtcNow.UtcDateTime));
    }

    private static DraftCompletedDto ToCompleted(Order order)
        => new(order.Id, RepairRequestRules.FormatNumber(order.Number), order.Status.ToString(), order.TrackingCode, order.Total);

    // --- el administrador -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<AdminDraftDto>> ListAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var list = await drafts.ListForPanelAsync(cancellationToken);
        var productIds = list.SelectMany(d => ReadContent(d).Items ?? []).Select(i => i.ProductId).Distinct().ToList();
        var names = productIds.Count == 0 ? [] : (await orders.ListProductsAsync(productIds, cancellationToken)).ToDictionary(p => p.Id, p => p.Name);

        return list.Select(d => new AdminDraftDto(
            d.Id, d.Type.ToString(), Summarize(d, ReadContent(d), names), Abbreviate(d.ConversationId), AsUtc(d.CreatedAtUtc), AsUtc(d.ExpiresAtUtc),
            d.StatusAt(now).ToString(), d.RequestedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList();
    }

    public async Task RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        var draft = await drafts.FindForUpdateAsync(id, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.DraftNotFound, "No se encontró ese borrador.");

        if (!draft.Revoke(clock.UtcNow.UtcDateTime)) return; // ya estaba anulado, vencido o completado: nada que cambiar ni que registrar
        audit.Record(Entity, draft.Id.ToString(), "Revoked", "Open", "Revoked"); // el historial nunca lleva el código del enlace
        await drafts.SaveAsync(cancellationToken);
    }

    public async Task<RevokeOpenDraftsDto> RevokeOpenAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var revoked = 0;
        foreach (var draft in await drafts.ListOpenForUpdateAsync(now, cancellationToken))
        {
            if (!draft.Revoke(now)) continue;
            audit.Record(Entity, draft.Id.ToString(), "Revoked", "Open", "Revoked");
            revoked++;
        }

        if (revoked > 0) await drafts.SaveAsync(cancellationToken);
        return new RevokeOpenDraftsDto(revoked);
    }

    // --- la tarea de fondo ------------------------------------------------------------------------------

    public async Task<int> ExpireAndPurgeAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var expired = 0;
        foreach (var draft in await drafts.ListExpiredOpenForUpdateAsync(now, cancellationToken))
            if (draft.MarkExpired(now)) expired++;
        if (expired > 0) await drafts.SaveAsync(cancellationToken);

        var purged = 0;
        foreach (var draft in await drafts.ListExpiredBeforeForUpdateAsync(now - options.PurgeAfter, cancellationToken))
        {
            if (!draft.IsPurgeableAt(now, options.PurgeAfter)) continue;

            // Las fotos de un borrador completado ya son de su orden: aquí quedan solo las que siguen en el borrador.
            var photos = await files.ListByOwnerAsync(OrderDraft.FileOwnerKind, draft.Id, cancellationToken);
            var stuck = false;
            foreach (var photo in photos)
            {
                try
                {
                    await storage.DeleteAsync(photo.Key, cancellationToken);
                }
                catch (StorageUnavailableException e)
                {
                    logger.LogWarning(e, "No se pudo borrar una foto del borrador {DraftId}; se reintenta en la próxima vuelta.", draft.Id);
                    stuck = true;
                    break;
                }

                files.Remove(photo);
            }

            if (stuck) continue;
            drafts.Remove(draft);
            purged++;
        }

        if (purged > 0) await drafts.SaveAsync(cancellationToken);
        return purged;
    }

    // --- ayudas -----------------------------------------------------------------------------------------

    private Task<OrderDraft?> FindByCodeAsync(string? code, CancellationToken cancellationToken)
        => string.IsNullOrEmpty(code) || code.Length > 200 ? Task.FromResult<OrderDraft?>(null) : drafts.FindByHashAsync(OrderDraft.ComputeHash(code), cancellationToken);

    /// <summary>BOR-06: caducado, usado, anulado, inexistente o alterado dan exactamente el mismo aviso, sin contenido.</summary>
    private static ApiException LinkInvalid()
        => new(HttpStatusCode.NotFound, ErrorCodes.DraftLinkInvalid, "Este enlace ya no es válido. Pide uno nuevo por WhatsApp.");

    private static DraftContent ReadContent(OrderDraft draft)
        => JsonSerializer.Deserialize<DraftContent>(draft.ContentJson, Json) ?? new DraftContent(null, null, null, null, null, null, null);

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string Abbreviate(string conversation) => conversation.Length <= 12 ? conversation : conversation[..8] + "…";

    private static string Summarize(OrderDraft draft, DraftContent content, IReadOnlyDictionary<Guid, string> names)
    {
        string Items() => string.Join(", ", (content.Items ?? []).Select(i => $"{i.Quantity} × {(names.TryGetValue(i.ProductId, out var n) ? n : "producto retirado")}"));
        var text = draft.Type switch
        {
            DraftType.Repair => $"Reparación: {content.BrandName}{(string.IsNullOrEmpty(content.Model) ? "" : " " + content.Model)}, {content.Symptoms?.Length ?? 0} síntoma(s)",
            DraftType.Installation => "Instalación: " + Items(),
            _ => "Electrónicos: " + Items(),
        };
        return text.Length > 160 ? text[..159] + "…" : text;
    }
}
