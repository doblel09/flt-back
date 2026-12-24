using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Visits;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Visits;

/// <summary>Distancia y tiempo por carretera con Google Routes (computeRoutes). Cualquier fallo es un <see cref="TravelProviderException"/>.</summary>
public sealed class GoogleRoutesTravelTimeProvider(HttpClient http, IOptions<TravelOptions> options) : ITravelTimeProvider
{
    public const string Endpoint = "https://routes.googleapis.com/directions/v2:computeRoutes";

    public async Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
    {
        var settings = options.Value.Google;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
            throw new TravelProviderException("Falta la clave de Google Routes (Travel:Google:ApiKey).");

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new
            {
                origin = new { location = new { latLng = new { latitude = from.Latitude, longitude = from.Longitude } } },
                destination = new { location = new { latLng = new { latitude = to.Latitude, longitude = to.Longitude } } },
                travelMode = "DRIVE",
                routingPreference = "TRAFFIC_UNAWARE",
            }),
        };
        request.Headers.Add("X-Goog-Api-Key", settings.ApiKey);
        request.Headers.Add("X-Goog-FieldMask", "routes.distanceMeters,routes.duration");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new TravelProviderException(response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                    ? "Google Routes respondió 429: se agotó su cuota."
                    : $"Google Routes respondió {(int)response.StatusCode}.");

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            if (!json.RootElement.TryGetProperty("routes", out var routes) || routes.GetArrayLength() == 0)
                throw new TravelProviderException("Google Routes no encontró una ruta.");

            var route = routes[0];
            var meters = route.TryGetProperty("distanceMeters", out var m) ? m.GetDecimal() : 0m; // sin el campo: 0 m (mismo punto)
            var seconds = route.TryGetProperty("duration", out var d) ? ParseSeconds(d.GetString()) : 0;
            return new TravelRoute(meters, seconds);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or FormatException or InvalidOperationException
                                      || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new TravelProviderException("No se pudo consultar Google Routes.", e);
        }
    }

    /// <summary>Google responde la duración como «123s».</summary>
    private static int ParseSeconds(string? text)
        => text is not null && text.EndsWith('s') && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? (int)Math.Round(s) : 0;
}
