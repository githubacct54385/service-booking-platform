using Microsoft.AspNetCore.HttpOverrides;

namespace Booking.Web.Security;

/// <summary>
/// Behind a host's proxy every request seems to come from the proxy over plain http. Naming the
/// header the proxy sets restores the visitor's address, which the rate limit counts by, and https.
/// Only set it where all traffic really does pass through that proxy, or visitors could forge it.
/// </summary>
public static class Proxy
{
    public static void UseProxyHeaders(this WebApplication app)
    {
        if (app.Configuration["Proxy:ClientIpHeader"] is not { Length: > 0 } header)
        {
            return;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardedForHeaderName = header,
        };
        // The proxy's own address isn't fixed, so it can't be listed.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        app.UseForwardedHeaders(options);
    }
}
