using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace UAI.ZeroVP.API.Instances;

/// <summary>
/// Identity of a running API instance: its identifier and the addresses it listens on.
/// <para>
/// The identifier comes from configuration (<c>Instance:Id</c>, or <c>Instance__Id</c> in the environment).
/// If not set, it is derived from the machine name and port: <c>{MachineName}-{port}</c>.
/// The port is read from <c>ASPNETCORE_URLS</c> / <c>--urls</c> / <c>urls</c>, or from
/// <c>ASPNETCORE_HTTP_PORTS</c> or <c>Kestrel:Endpoints</c>. Only when none of these is set does
/// the identity fall back to Kestrel's default address <see cref="DefaultUrl"/> (port 5000).
/// </para>
/// </summary>
public sealed class InstanceIdentity : IInstanceIdentity
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Instance";

    /// <summary>Address Kestrel listens on when no other address is configured.</summary>
    public const string DefaultUrl = "http://localhost:5000";

    private static readonly Regex AddressPattern = new(
        @"^\s*(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*)://(?<host>\[[^\]]*\]|[^:/\s]+)(?::(?<port>\d+))?",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Creates an identity from resolved values (in tests and <see cref="FromConfiguration"/>).</summary>
    /// <param name="id">Instance identifier; must not be empty.</param>
    /// <param name="configuredUrls">Configured URLs - used until the server reports its actual listening addresses.</param>
    /// <param name="timeProvider">Provider used to capture the monotonic startup timestamp; defaults to the system provider.</param>
    public InstanceIdentity(string id, IReadOnlyList<string> configuredUrls, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(configuredUrls);

        Id = id;
        ConfiguredUrls = configuredUrls;
        StartupTimestamp = (timeProvider ?? TimeProvider.System).GetTimestamp();
    }

    /// <summary>Instance identifier (configured, or derived from machine name and port).</summary>
    public string Id { get; }

    /// <summary>Addresses the instance is configured to listen on.</summary>
    public IReadOnlyList<string> ConfiguredUrls { get; }

    /// <summary>Monotonic timestamp captured when this instance identity was created.</summary>
    public long StartupTimestamp { get; }

    /// <summary>Builds the instance identity from application configuration.</summary>
    /// <param name="configuration">Configuration (appsettings, environment variables, command-line arguments).</param>
    /// <param name="machineName">Machine name; defaults to <see cref="Environment.MachineName"/>.</param>
    /// <param name="processId">Process ID used when the port cannot be determined (e.g. port 0); defaults to the current process.</param>
    /// <param name="timeProvider">Provider used to capture the monotonic startup timestamp; defaults to the system provider.</param>
    public static InstanceIdentity FromConfiguration(
        IConfiguration configuration,
        string? machineName = null,
        int? processId = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var urls = ResolveConfiguredUrls(configuration);
        var configuredId = configuration[$"{SectionName}:Id"]?.Trim();

        var id = string.IsNullOrEmpty(configuredId)
            ? BuildDefaultId(urls, machineName ?? Environment.MachineName, processId ?? Environment.ProcessId)
            : configuredId;

        return new InstanceIdentity(id, urls, timeProvider);
    }

    /// <summary>
    /// Returns the addresses the server is actually listening on. Until the server starts
    /// (or when running on a test server without addresses), returns the configured URLs.
    /// </summary>
    public IReadOnlyList<string> GetListeningUrls(IServer server)
    {
        ArgumentNullException.ThrowIfNull(server);

        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;

        return addresses is { Count: > 0 } ? addresses.ToArray() : ConfiguredUrls;
    }

    /// <summary>
    /// Extracts the port from an address such as <c>http://localhost:5258</c>, <c>http://*:8080</c>, or <c>http://[::1]:5000</c>.
    /// When no port is specified, returns the scheme default port (80 / 443). Invalid addresses evaluate to <c>null</c>.
    /// </summary>
    public static int? TryGetPort(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        Match match;

        try
        {
            match = AddressPattern.Match(address);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        if (!match.Success || string.Equals(match.Groups["host"].Value, "unix", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (match.Groups["port"].Success)
        {
            var parsed = int.TryParse(match.Groups["port"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var port);

            return parsed && port <= 65535 ? port : null;
        }

        var scheme = match.Groups["scheme"].Value;

        if (string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            return 443;
        }

        return string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) ? 80 : null;
    }

    private static string BuildDefaultId(IReadOnlyList<string> urls, string machineName, int processId)
    {
        var port = urls.Count > 0 ? TryGetPort(urls[0]) : null;

        // Port 0 = the OS assigns an ephemeral port on startup; process ID is then the only stable differentiator.
        return port is > 0
            ? $"{machineName}-{port.Value.ToString(CultureInfo.InvariantCulture)}"
            : $"{machineName}-{processId.ToString(CultureInfo.InvariantCulture)}";
    }

    private static IReadOnlyList<string> ResolveConfiguredUrls(IConfiguration configuration)
    {
        // 1) ASPNETCORE_URLS, DOTNET_URLS, --urls, or the "urls" key in appsettings.
        var urls = Split(configuration["urls"]).ToList();

        if (urls.Count > 0)
        {
            return urls;
        }

        // 2) ASPNETCORE_HTTP_PORTS / ASPNETCORE_HTTPS_PORTS (e.g. .NET 8+ Docker images).
        urls.AddRange(Split(configuration["http_ports"]).Select(port => $"http://*:{port}"));
        urls.AddRange(Split(configuration["https_ports"]).Select(port => $"https://*:{port}"));

        if (urls.Count > 0)
        {
            return urls;
        }

        // 3) Kestrel:Endpoints:<name>:Url
        urls.AddRange(configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .Select(endpoint => endpoint["Url"])
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Select(url => url!.Trim()));

        // 4) Kestrel default address.
        return urls.Count > 0 ? urls : new[] { DefaultUrl };
    }

    private static IEnumerable<string> Split(string? value) =>
        (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
