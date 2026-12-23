using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// El servidor de pruebas no trae dirección de conexión. Con la cabecera X-Test-Remote-Ip la prueba decide de qué dirección
/// "llega" la petición (por ejemplo, la del túnel de Cloudflare). Va antes que todo el resto de la API.
/// </summary>
public sealed class TestRemoteAddressFilter : IStartupFilter
{
    public const string Header = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, continuation) =>
        {
            if (context.Request.Headers.TryGetValue(Header, out var ip) && IPAddress.TryParse(ip.ToString(), out var address))
                context.Connection.RemoteIpAddress = address;
            await continuation();
        });
        next(app);
    };
}
