using Microsoft.AspNetCore.HttpOverrides;

namespace CineCalendar.Services;

/// <summary>
/// Which hops may say what the original scheme was. cloudflared ends TLS and talks plain HTTP to the app, so without
/// this the sign-in cookie never gets Secure and the Pocket ID callback address is built with <c>http://</c>.
/// </summary>
internal static class ProxyNetworks
{
    public const string Section = "ForwardedHeaders:KnownNetworks";

    /// <summary>Private ranges, which cover cloudflared in another container or on the LAN. Loopback is always trusted.</summary>
    private static readonly string[] Defaults = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7"];

    public static IServiceCollection AddProxyNetworks(this IServiceCollection services, IConfiguration configuration)
    {
        var networks = configuration.GetSection(Section).Get<string[]>() is { Length: > 0 } configured ? configured : Defaults;
        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            // Not X-Forwarded-Host: cloudflared passes the real Host through, and trusting a forwarded one would let a
            // LAN client choose where redirects point.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var network in networks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });
    }
}
