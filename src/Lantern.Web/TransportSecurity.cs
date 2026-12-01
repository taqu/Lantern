using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;

namespace Lantern.Web;

internal static class TransportSecurity
{
    public static ForwardedHeadersOptions? Configure(WebApplicationBuilder builder, bool requireHttps)
    {
        if (builder.Configuration.GetValue<bool>("ForwardedHeaders_Enabled") ||
            string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Environment.GetEnvironmentVariable("DOTNET_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Disable automatic forwarded headers and configure Security:TrustedProxies with the immediate proxy IP addresses.");
        }

        string[] proxies = (builder.Configuration["Security:TrustedProxies"] ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (proxies.Length == 0)
        {
            if (requireHttps)
                builder.Services.AddHostedService<HttpsEndpointCheck>();
            return null;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
            RequireHeaderSymmetry = true
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (string proxy in proxies)
        {
            if (!IPAddress.TryParse(proxy, out IPAddress? address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.Any.MapToIPv6()))
            {
                throw new InvalidOperationException("Security:TrustedProxies entries must be individual proxy IP addresses.");
            }
            options.KnownProxies.Add(address);
        }
        return options;
    }

    private sealed class HttpsEndpointCheck(IServer server) : IHostedLifecycleService
    {
        public Task StartedAsync(CancellationToken cancellationToken)
        {
            var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
            if (addresses?.Any(address => address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) != true)
            {
                throw new InvalidOperationException(
                    "Security:RequireHttps needs a bound Kestrel HTTPS endpoint or a TLS-terminating proxy configured in Security:TrustedProxies.");
            }
            return Task.CompletedTask;
        }

        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
