using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using Flt.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Flt.Api.Bot;

/// <summary>Un error documentado: el estado, el código fijo y un mensaje de ejemplo en español.</summary>
internal sealed record BotErrorDoc(int Status, string Code, string Message);

/// <summary>Lo que se escribe a mano de cada ruta del chatbot: texto en español, ejemplos y errores. La ruta, el método, los parámetros y los tipos salen de los controladores.</summary>
internal sealed record BotOperationDoc(string Summary, string Description, string? RequestExample, string? ResponseExample, params BotErrorDoc[] Errors);

/// <summary>
/// BOR-10: <c>GET /openapi/bot.json</c>. Un documento OpenAPI 3.1 solo con las rutas <c>/v1/bot/…</c>, para armar las herramientas HTTP de n8n.
/// Las rutas, los parámetros y los esquemas se leen de los controladores reales (así no se desalinean); los textos y ejemplos en español están aquí,
/// y una prueba falla si una ruta del chatbot no tiene su texto. Es público porque no tiene secretos: las rutas siguen pidiendo la clave.
/// </summary>
public sealed class BotOpenApiBuilder(IApiDescriptionGroupCollectionProvider apis)
{
    private const string Id1 = "3f2c1a9e-5b7d-4c1e-9a52-0d6f8e1b7a10";
    private const string Id2 = "b7d1e0c4-2a6f-4e8b-8c35-91a4f7d2c6e3";

    private static readonly BotErrorDoc Unauthenticated = new(401, ErrorCodes.InvalidApiKey, "La clave del chatbot no es válida.");
    private static readonly BotErrorDoc TooMany = new(429, ErrorCodes.TooManyRequests, "Hiciste muchas solicitudes. Espera 1 minuto e intenta de nuevo.");
    private static readonly BotErrorDoc ConversationMissing = new(400, ErrorCodes.ConversationRequired, RequireConversationAttribute.Message);
    private static readonly BotErrorDoc InvalidFieldsError = new(400, ErrorCodes.InvalidRequest, "Revisa los campos marcados: items.");
    private static readonly BotErrorDoc ExtraField = new(400, ErrorCodes.DraftFieldNotAllowed, "El borrador no acepta «price»: el precio, el cobro, el estado y las horas los calcula el servidor al completar.");
    private static readonly BotErrorDoc PersonalData = new(400, ErrorCodes.DraftPersonalData, "El borrador no lleva datos personales: el cliente los escribe en el enlace. Quita «phone».");
    private static readonly BotErrorDoc InvalidDay = new(400, ErrorCodes.DraftInvalidDay, "Ese día no está disponible: elige uno de los próximos 14 días con horas publicadas, con formato «2026-03-11».");
    private static readonly BotErrorDoc NoStock = new(400, ErrorCodes.InsufficientStock, "No hay existencia suficiente. Videoportero Kocom: quedan 2.");
    private static readonly BotErrorDoc KeyReused = new(409, ErrorCodes.DraftKeyReused, "Ese código de creación ya se usó para otro tipo de borrador. Usa un código nuevo.");
    private static readonly BotErrorDoc OpenLimit = new(429, ErrorCodes.DraftLimitReached, "Esta conversación ya tiene 3 borradores abiertos. Espera a que venzan o el cliente complete uno.");
    private static readonly BotErrorDoc PointNotFound = new(400, ErrorCodes.PickupPointNotFound, "Ese punto de recogida no existe o no está disponible.");

    private static readonly Dictionary<string, BotOperationDoc> Docs = new()
    {
        ["GET /v1/bot/ping"] = new(
            "Comprobar la clave",
            "Devuelve el nombre de la clave y la hora del servidor. Sirve para probar que las credenciales de n8n funcionan; no trae datos del negocio.",
            null, """{ "name": "n8n", "time": "2026-03-10T15:00:00+00:00" }"""),

        ["GET /v1/bot/catalog"] = new(
            "Buscar en el catálogo",
            "El catálogo público con la clave del chatbot: solo productos activos y con existencia, de intercomunicación (con instalación) y electrónicos nuevos o usados. "
            + "Trae el precio de hoy, la garantía (o las condiciones, en usados), el estado «New» o «Used» y el enlace de la web. El `id` es el que se manda en los borradores. "
            + "`apartmentCapacity` (de 1 a 999) solo viene en las centrales: los apartamentos que soportan; un producto sin ese campo no es una central (p. ej. un teléfono). Para un edificio, compara su cantidad de apartamentos con ese número y ofrece una central que alcance; la API no lo valida. "
            + "No trae la existencia exacta ni tarifas de distancia: el cobro de una visita se calcula con la dirección del cliente. Devuelve hasta 50 productos; afina con `q`.",
            null,
            $$"""
            [{ "id": "{{Id1}}", "area": "Intercom", "name": "Videoportero Kocom", "model": "KVM-714", "brand": "Kocom", "category": "Videoportero",
               "price": 6500, "usage": "New", "condition": null, "description": "Monitor a color de 7 pulgadas.", "warrantyLabel": "Garantía",
               "warranty": "90 días de garantía. Cubre defectos de fábrica.", "apartmentCapacity": 40, "url": "https://www.flt.example/equipos/{{Id1}}" }]
            """,
            new BotErrorDoc(400, ErrorCodes.InvalidRequest, "El área debe ser «intercom» (equipos de intercomunicación) o «electronics» (electrónicos).")),

        ["GET /v1/bot/pickup-points"] = new(
            "Listar los puntos de recogida",
            "Los puntos de recogida activos que tienen horas libres en los próximos 14 días, con su dirección pública y su ubicación. El `id` es el `pickupPointId` de los borradores de electrónicos.",
            null,
            $$"""[{ "id": "{{Id2}}", "name": "Punto Centro", "address": "Calle Ficticia 123, Santo Domingo Este", "latitude": 18.4861, "longitude": -69.8312 }]"""),

        ["GET /v1/bot/available-days"] = new(
            "Consultar los días con horas",
            "Los días de los próximos 14 en que hay horas publicadas libres. Para `area=electronics` hay que mandar `pickupPointId` (las horas son de cada punto). "
            + "Nunca devuelve horas: la hora la elige el cliente en su enlace, con su dirección. Elegir un día de aquí no aparta nada.",
            null,
            """{ "area": "Intercom", "pickupPointId": null, "days": [{ "date": "2026-03-11", "label": "miércoles 11 de marzo" }, { "date": "2026-03-13", "label": "viernes 13 de marzo" }] }""",
            new BotErrorDoc(400, ErrorCodes.InvalidRequest, "El área debe ser «intercom» (equipos de intercomunicación) o «electronics» (electrónicos)."),
            new BotErrorDoc(400, ErrorCodes.InvalidPickupPoint, "Falta el punto de recogida: manda pickupPointId con el id de GET /v1/bot/pickup-points."),
            PointNotFound),

        ["POST /v1/bot/drafts/repair"] = new(
            "Crear un borrador de reparación",
            "Prepara la reparación de un equipo sin crear la orden: guarda la marca, el modelo, los síntomas y las fotos, y devuelve el enlace privado que el cliente abre para escribir sus datos, "
            + "elegir la hora y confirmar. El enlace vence en 24 horas. Nunca mandes nombre, teléfono, correo ni dirección: el servidor los rechaza. "
            + "Repetir la misma `idempotencyKey` devuelve el mismo borrador y el mismo enlace. Hay un máximo de 3 borradores abiertos por conversación. "
            + "Síntomas: NoRing, NoAudio, DoesNotOpen, NoImage, Other (con `description`). Escribe la marca en `otherBrand` si no tienes su id. "
            + "`apartmentCount` (de 1 a 999) es opcional: si el cliente dice que es un edificio, pregunta cuántos apartamentos tiene y mándalo; queda en la orden y el cliente lo revisa en su enlace. No lo mandes si no es un edificio o no lo sabe. "
            + "`propertyType` (`House`, `Apartment` o `Building`) es opcional: el tipo de inmueble que el cliente dijo en el chat; si dice que son varios apartamentos, manda `Building`. El enlace lo muestra ya elegido y el cliente puede cambiarlo; al completar vale lo que él deje. Otro valor da 400 `SOLICITUD_INVALIDA`.",
            $$"""
            { "idempotencyKey": "conv-8f2a-1", "otherBrand": "Kocom", "model": "KS-100", "symptoms": ["NoRing", "NoAudio"],
              "description": "El timbre no suena desde la lluvia", "propertyType": "Building", "apartmentCount": 24,"requestedDate": "2026-03-11", "fileIds": ["{{Id1}}"] }
            """,
            $$"""{ "id": "{{Id2}}", "type": "Repair", "link": "https://www.flt.example/completar/p4R7x…", "expiresAt": "2026-03-11T15:00:00Z", "requestedDate": "2026-03-11" }""",
            ConversationMissing, InvalidFieldsError with { Message = "Revisa los campos marcados: symptoms." }, ExtraField, PersonalData,
            new BotErrorDoc(400, ErrorCodes.DraftInvalidPhotos, "Las fotos no son válidas: sube hasta 3 con POST /v1/bot/files en esta conversación."), InvalidDay, KeyReused, OpenLimit),

        ["POST /v1/bot/drafts/installation"] = new(
            "Crear un borrador de instalación",
            "Prepara la compra de equipos con instalación sin crear la orden. `items` lleva el `id` de cada producto de `GET /v1/bot/catalog` (área Intercom) y su cantidad de 1 a 10. "
            + "El precio, el cobro, la cobertura y las horas se calculan al completar, en el servidor. El enlace vence en 24 horas. `requestedDate` es opcional: un día de `GET /v1/bot/available-days`. "
            + "`propertyType` (`House`, `Apartment` o `Building`) es opcional: el tipo de inmueble que el cliente dijo en el chat; el enlace lo muestra ya elegido y el cliente puede cambiarlo. Otro valor da 400 `SOLICITUD_INVALIDA`.",
            $$"""{ "idempotencyKey": "conv-8f2a-2", "items": [{ "productId": "{{Id1}}", "quantity": 2 }], "propertyType": "Apartment", "requestedDate": "2026-03-11" }""",
            $$"""{ "id": "{{Id2}}", "type": "Installation", "link": "https://www.flt.example/completar/p4R7x…", "expiresAt": "2026-03-11T15:00:00Z", "requestedDate": "2026-03-11" }""",
            ConversationMissing, InvalidFieldsError, ExtraField, PersonalData, NoStock,
            new BotErrorDoc(400, ErrorCodes.ProductWithoutInstallation, "Ese equipo todavía no tiene tiempo de instalación definido."), InvalidDay, KeyReused, OpenLimit),

        ["POST /v1/bot/drafts/electronics"] = new(
            "Crear un borrador de electrónicos",
            "Prepara una orden de electrónicos para recoger sin crearla. `pickupPointId` sale de `GET /v1/bot/pickup-points` e `items` del catálogo (área Electronics). "
            + "La hora de recogida la elige el cliente en su enlace, que vence en 24 horas. `requestedDate` es opcional: un día de `GET /v1/bot/available-days` de ese punto.",
            $$"""{ "idempotencyKey": "conv-8f2a-3", "pickupPointId": "{{Id2}}", "items": [{ "productId": "{{Id1}}", "quantity": 1 }], "requestedDate": "2026-03-11" }""",
            $$"""{ "id": "{{Id2}}", "type": "Electronics", "link": "https://www.flt.example/completar/p4R7x…", "expiresAt": "2026-03-11T15:00:00Z", "requestedDate": "2026-03-11" }""",
            ConversationMissing, InvalidFieldsError, ExtraField, PersonalData, NoStock, PointNotFound, InvalidDay, KeyReused, OpenLimit),

        ["POST /v1/bot/files"] = new(
            "Subir una foto de un equipo a reparar",
            "Sube una foto (JPG, PNG o WebP reales, hasta 10 MB) como `multipart/form-data` en el campo `file`. Queda sin dueño hasta que un borrador de reparación de esta misma conversación "
            + "la reclame con `fileIds` (hasta 3 por borrador); si nadie la reclama, se borra a las 24 horas. "
            + "Una conversación puede tener como máximo 3 fotos sin reclamar: con la cuarta responde 429 `FOTOS_SIN_RECLAMAR_MAXIMAS`; crea el borrador con ellas o espera a que venzan.",
            null,
            $$"""{ "id": "{{Id1}}", "fileName": "foto.png", "contentType": "image/png", "size": 20480, "purpose": "CustomerPhoto" }""",
            ConversationMissing,
            new BotErrorDoc(400, ErrorCodes.NoFile, "Elige una foto para subir."),
            new BotErrorDoc(400, ErrorCodes.InvalidFile, "Ese archivo no es una foto válida. Usa JPG, PNG o WebP."),
            new BotErrorDoc(400, ErrorCodes.FileTooLarge, "La foto pesa más de 10 MB. Elige una más liviana."),
            new BotErrorDoc(429, ErrorCodes.UnclaimedPhotosLimitReached, "Ya hay 3 fotos sin usar en esta conversación. Crea el borrador con ellas o espera a que venzan.")),
    };

    private static readonly Dictionary<string, (string Description, string Example)> QueryDocs = new()
    {
        ["area"] = ("`intercom` (equipos de intercomunicación con instalación) o `electronics` (electrónicos).", "intercom"),
        ["q"] = ("Texto para buscar en el nombre, el modelo o la marca.", "videoportero"),
        ["pickupPointId"] = ("El `id` de un punto de GET /v1/bot/pickup-points. Obligatorio con `area=electronics`; con `intercom` no se manda.", Id2),
    };

    private string? _json;

    public string Json => _json ??= Build().ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>Las rutas del chatbot que ve el explorador de la API, como «GET /v1/bot/ping». Las pruebas las comparan con el documento.</summary>
    public IReadOnlyList<string> RouteKeys => BotDescriptions().Select(KeyOf).Order().ToList();

    private IEnumerable<ApiDescription> BotDescriptions()
        => apis.ApiDescriptionGroups.Items.SelectMany(g => g.Items)
            .Where(d => d.ActionDescriptor is ControllerActionDescriptor c && typeof(BotControllerBase).IsAssignableFrom(c.ControllerTypeInfo) && d.HttpMethod is not null);

    private static string PathOf(ApiDescription d) => "/" + (d.RelativePath ?? "").TrimStart('/');

    private static string KeyOf(ApiDescription d) => $"{d.HttpMethod!.ToUpperInvariant()} {PathOf(d)}";

    public JsonObject Build()
    {
        var paths = new JsonObject();
        foreach (var description in BotDescriptions().OrderBy(PathOf).ThenBy(d => d.HttpMethod))
        {
            var key = KeyOf(description);
            var docs = Docs.TryGetValue(key, out var found) ? found : new BotOperationDoc("Sin descripción", "Esta ruta todavía no tiene texto.", null, null);
            var path = PathOf(description);
            if (paths[path] is not JsonObject item) paths[path] = item = new JsonObject();
            item[description.HttpMethod!.ToLowerInvariant()] = BuildOperation(description, docs);
        }

        return new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject
            {
                ["title"] = "API del chatbot de FLT Technologies",
                ["version"] = "1",
                ["description"] = "Rutas `/v1/bot/…` que usa el flujo de n8n del chatbot. El chatbot nunca crea órdenes: lee el catálogo, los puntos de recogida y los días con horas, "
                                  + "y prepara borradores sin datos personales que el cliente completa en un enlace privado (vence en 24 horas). "
                                  + "Toda petición lleva la clave en `X-Api-Key` (va en las credenciales de n8n, nunca en el texto del modelo); las que escriben llevan además `X-Conversation-Id`. "
                                  + "Todos los errores son `{ code, message, data? }`: el `code` es fijo y el `message` está en español, listo para explicárselo al cliente.",
            },
            ["tags"] = new JsonArray(new JsonObject { ["name"] = "Chatbot", ["description"] = "Lectura del catálogo y borradores de orden." }),
            ["security"] = new JsonArray(new JsonObject { ["ChatbotKey"] = new JsonArray() }),
            ["paths"] = paths,
            ["webhooks"] = BuildWebhooks(),
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject
                {
                    ["ChatbotKey"] = new JsonObject { ["type"] = "apiKey", ["in"] = "header", ["name"] = ChatbotKeyDefaults.KeyHeader, ["description"] = "La clave del chatbot que crea el administrador en Ajustes." },
                },
                ["schemas"] = new JsonObject
                {
                    ["Error"] = JsonNode.Parse("""
                        { "type": "object", "required": ["code", "message"],
                          "properties": { "code": { "type": "string", "description": "Código fijo, en mayúsculas." },
                                          "message": { "type": "string", "description": "Mensaje en español para la persona." },
                                          "data": { "type": ["object", "null"], "additionalProperties": true, "description": "Detalle: por ejemplo `fields`, los campos con problema." } } }
                        """),
                },
            },
        };
    }

    /// <summary>
    /// AVI-09 (028.6): el aviso que la API manda a n8n cuando el cliente completa su borrador. Va en <c>webhooks</c> de OpenAPI 3.1: no es una ruta de esta API (no hay
    /// nada que llamar) sino lo que n8n debe recibir. Los campos son los de <see cref="Flt.Domain.Notices.NoticePayload"/>; una prueba comprueba que no se desalinean.
    /// </summary>
    private static JsonObject BuildWebhooks() => new()
    {
        ["orderCompleted"] = new JsonObject
        {
            ["post"] = new JsonObject
            {
                ["tags"] = new JsonArray("Chatbot"),
                ["operationId"] = "orderCompletedWebhook",
                ["summary"] = "Aviso de orden completada (la API llama a n8n)",
                ["description"] = "Lo manda la API, no el chatbot: cuando el cliente completa el enlace de un borrador y nace su orden, la API hace un POST firmado a la dirección del webhook de n8n "
                                  + "(variable `Notices__WebhookUrl` de la API; el secreto compartido es `Notices__SigningSecret`). El aviso NO lleva nombre, teléfono, correo ni dirección: "
                                  + "n8n escribe al contacto de la conversación que guardó cuando creó el borrador, y `draftId` es el id que devolvió `POST /v1/bot/drafts/…`. \n\n"
                                  + "**Firma.** `X-Flt-Signature` = `sha256=` + HMAC-SHA256 en hexadecimal (minúsculas) del texto `{timestamp}.{cuerpo}` (la hora de `X-Flt-Timestamp`, un punto y el cuerpo exacto recibido, sin reformatear), con el secreto compartido. "
                                  + "n8n debe rechazar lo que no coincida o tenga una hora de más de 5 minutos de diferencia. \n\n"
                                  + "**Respuesta y reintentos.** Responde cualquier 2xx apenas lo recibas. Si la API no recibe un 2xx (otro estado, error de conexión o más de 10 segundos), reintenta con espera creciente "
                                  + "(1, 2, 4, 8… minutos, hasta 60 entre intentos) durante 6 horas desde que nació el aviso; después lo deja como fallido y lo registra. Cada reintento manda el mismo cuerpo y el mismo `noticeId` "
                                  + "(también en `X-Flt-Notice-Id`) con una hora y una firma nuevas: guarda los `noticeId` ya atendidos para no escribirle dos veces al cliente. "
                                  + "No sigue redirecciones: la dirección configurada debe responder directamente.",
                ["security"] = new JsonArray(),
                ["parameters"] = new JsonArray(
                    HeaderParameter(Flt.Domain.Notices.NoticeSignature.TimestampHeader, new JsonObject { ["type"] = "integer", ["format"] = "int64" }, "La hora del envío en segundos UNIX (UTC). Es parte de lo que se firma.", "1773154800"),
                    HeaderParameter(Flt.Domain.Notices.NoticeSignature.SignatureHeader, new JsonObject { ["type"] = "string", ["pattern"] = "^sha256=[0-9a-f]{64}$" }, "`sha256=` + HMAC-SHA256 hexadecimal de `{timestamp}.{cuerpo}` con el secreto `Notices__SigningSecret`.", "sha256=9f2c…e41b"),
                    HeaderParameter(Flt.Domain.Notices.NoticeSignature.NoticeIdHeader, new JsonObject { ["type"] = "string", ["format"] = "uuid" }, "El mismo `noticeId` del cuerpo: fijo en todos los reintentos de ese aviso.", Id1)),
                ["requestBody"] = new JsonObject
                {
                    ["required"] = true,
                    ["content"] = new JsonObject
                    {
                        ["application/json"] = new JsonObject
                        {
                            ["schema"] = JsonNode.Parse("""
                                { "type": "object", "additionalProperties": false,
                                  "required": ["noticeId", "event", "draftId", "orderNumber", "trackingCode", "type", "channel", "appointment", "total", "createdAt"],
                                  "properties": {
                                    "noticeId": { "type": "string", "format": "uuid", "description": "El id del aviso. Fijo en los reintentos: úsalo para no atender dos veces." },
                                    "event": { "type": "string", "enum": ["order.completed"], "description": "Hoy solo existe este evento." },
                                    "draftId": { "type": "string", "format": "uuid", "description": "El id del borrador que devolvió POST /v1/bot/drafts/…: con él n8n encuentra el contacto del chat." },
                                    "orderNumber": { "type": "string", "description": "El número visible de la orden, con ceros: «0007»." },
                                    "trackingCode": { "type": "string", "description": "El código del enlace de seguimiento de la orden." },
                                    "type": { "type": "string", "enum": ["Repair", "Installation", "Electronics"], "description": "Reparación, compra con instalación o electrónicos." },
                                    "channel": { "type": "string", "enum": ["Chatbot"] },
                                    "appointment": { "type": ["object", "null"], "additionalProperties": false, "required": ["date", "time"],
                                                     "description": "La cita (visita, instalación o recogida) en hora de Santo Domingo; null si la orden no tiene cita.",
                                                     "properties": { "date": { "type": "string", "format": "date", "description": "«2026-03-11»." }, "time": { "type": "string", "pattern": "^[0-2][0-9]:[0-5][0-9]$", "description": "«08:30»." } } },
                                    "total": { "type": ["number", "null"], "description": "El total en pesos dominicanos; null si todavía no se puede calcular." },
                                    "createdAt": { "type": "string", "format": "date-time", "description": "Cuándo nació la orden, en UTC." }
                                  } }
                                """),
                            ["example"] = JsonNode.Parse($$"""
                                { "noticeId": "{{Id1}}", "event": "order.completed", "draftId": "{{Id2}}", "orderNumber": "0007", "trackingCode": "p4R7xKq2nW9sYt1B",
                                  "type": "Installation", "channel": "Chatbot", "appointment": { "date": "2026-03-11", "time": "08:30" }, "total": 7550.5, "createdAt": "2026-03-10T15:00:00Z" }
                                """),
                        },
                    },
                },
                ["responses"] = new JsonObject
                {
                    ["200"] = new JsonObject { ["description"] = "Recibido. Cualquier respuesta 2xx se cuenta como entregada y no se reintenta." },
                    ["default"] = new JsonObject { ["description"] = "Cualquier otro estado (o no responder en 10 segundos) se reintenta con el mismo `noticeId`, durante 6 horas." },
                },
            },
        },
    };

    private static JsonObject HeaderParameter(string name, JsonObject schema, string description, string example)
        => new() { ["name"] = name, ["in"] = "header", ["required"] = true, ["schema"] = schema, ["description"] = description, ["example"] = example };

    private JsonObject BuildOperation(ApiDescription description, BotOperationDoc docs)
    {
        var action = (ControllerActionDescriptor)description.ActionDescriptor;
        var needsConversation = action.FilterDescriptors.Any(f => f.Filter is RequireConversationAttribute) || action.MethodInfo.GetCustomAttributes(typeof(RequireConversationAttribute), true).Length > 0;

        var parameters = new JsonArray();
        foreach (var p in description.ParameterDescriptions.Where(p => p.Source == BindingSource.Query))
        {
            QueryDocs.TryGetValue(p.Name, out var doc);
            parameters.Add(new JsonObject
            {
                ["name"] = p.Name, ["in"] = "query", ["required"] = false, ["description"] = doc.Description ?? "", ["schema"] = new JsonObject { ["type"] = "string" }, ["example"] = doc.Example,
            });
        }

        parameters.Add(new JsonObject
        {
            ["name"] = ChatbotKeyDefaults.ConversationHeader, ["in"] = "header", ["required"] = needsConversation, ["schema"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[A-Za-z0-9_-]{1,100}$" },
            ["description"] = needsConversation ? "Obligatorio: el id de la conversación (1 a 100 letras, números, guion o guion bajo). Los límites y el máximo de borradores cuentan por conversación."
                                                : "Opcional: el id de la conversación, para que el límite de uso cuente por conversación.",
            ["example"] = "conversacion-7f3a9c",
        });

        var operation = new JsonObject
        {
            ["tags"] = new JsonArray("Chatbot"),
            ["operationId"] = JsonNamingPolicy.CamelCase.ConvertName(action.ActionName),
            ["summary"] = docs.Summary,
            ["description"] = docs.Description,
            ["parameters"] = parameters,
        };

        var body = description.ParameterDescriptions.FirstOrDefault(p => p.Source == BindingSource.Body);
        if (body is not null)
        {
            var content = new JsonObject { ["schema"] = SchemaOf(body.Type) };
            if (docs.RequestExample is not null) content["example"] = JsonNode.Parse(docs.RequestExample);
            operation["requestBody"] = new JsonObject { ["required"] = true, ["content"] = new JsonObject { ["application/json"] = content } };
        }
        else if (description.ParameterDescriptions.Any(p => p.Source == BindingSource.FormFile || p.Source == BindingSource.Form))
        {
            operation["requestBody"] = new JsonObject
            {
                ["required"] = true,
                ["content"] = new JsonObject
                {
                    ["multipart/form-data"] = new JsonObject
                    {
                        ["schema"] = new JsonObject
                        {
                            ["type"] = "object", ["required"] = new JsonArray("file"),
                            ["properties"] = new JsonObject { ["file"] = new JsonObject { ["type"] = "string", ["format"] = "binary" } },
                        },
                    },
                },
            };
        }

        var responses = new JsonObject();
        foreach (var response in description.SupportedResponseTypes.Where(r => r.StatusCode is >= 200 and < 300))
        {
            var content = new JsonObject();
            if (response.Type is { } type && type != typeof(void))
            {
                var media = new JsonObject { ["schema"] = SchemaOf(type) };
                if (docs.ResponseExample is not null) media["example"] = JsonNode.Parse(docs.ResponseExample);
                content["application/json"] = media;
            }

            responses[response.StatusCode.ToString()] = new JsonObject { ["description"] = response.StatusCode == 201 ? "Creado." : "Correcto.", ["content"] = content };
        }

        var errors = docs.Errors.Append(Unauthenticated).Append(TooMany).ToList();
        foreach (var group in errors.GroupBy(e => e.Status).OrderBy(g => g.Key))
        {
            var examples = new JsonObject();
            foreach (var e in group.DistinctBy(e => e.Code))
                examples[e.Code] = new JsonObject { ["summary"] = e.Code, ["value"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message } };

            responses[group.Key.ToString()] = new JsonObject
            {
                ["description"] = group.Key switch { 400 => "Solicitud inválida.", 401 => "Falta la clave del chatbot o no es válida.", 409 => "Conflicto.", _ => "Demasiadas solicitudes." },
                ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = new JsonObject { ["$ref"] = "#/components/schemas/Error" }, ["examples"] = examples } },
            };
        }

        operation["responses"] = responses;
        return operation;
    }

    /// <summary>El esquema de un tipo, con los nombres y los tipos de lo que de verdad viaja. El campo que atrapa lo desconocido no es parte del contrato.</summary>
    private static JsonNode SchemaOf(Type type)
    {
        var schema = JsonSchemaExporter.GetJsonSchemaAsNode(JsonSerializerOptions.Web, type, new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });
        if (schema is JsonObject { } root && root["properties"] is JsonObject properties)
        {
            properties.Remove("extra");
            // Los borradores piden siempre su código de creación (BOR-03).
            if (properties.ContainsKey("idempotencyKey")) root["required"] = new JsonArray("idempotencyKey");
        }

        return schema;
    }
}
