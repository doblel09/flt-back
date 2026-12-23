using System.Net;
using Flt.Application.RateLimiting;

namespace Flt.Api.RateLimiting;

/// <summary>LIM-03: de quién es esta petición. Las redes del túnel salen de <c>RateLimits:TrustedProxies</c>.</summary>
public sealed class VisitorResolver(RateLimitOptions options)
{
    private readonly IReadOnlyList<IPNetwork> _trusted =
        (options.TrustedProxies ?? []).Select(VisitorAddress.ParseNetwork).OfType<IPNetwork>().ToList();

    public string Resolve(HttpContext context)
        => VisitorAddress.Resolve(context.Connection.RemoteIpAddress, context.Request.Headers[VisitorAddress.Header].ToString(), _trusted);
}
