using Microsoft.AspNetCore.Hosting.Server;

namespace UAI.ZeroVP.API.Instances;

/// <summary>Provides the identity and startup timestamp of a running API instance.</summary>
public interface IInstanceIdentity
{
    /// <summary>Instance identifier (configured, or derived from machine name and port).</summary>
    string Id { get; }

    /// <summary>Addresses the instance is configured to listen on.</summary>
    IReadOnlyList<string> ConfiguredUrls { get; }

    /// <summary>Monotonic timestamp captured when this instance identity was created.</summary>
    long StartupTimestamp { get; }

    /// <summary>Returns the addresses the server is actually listening on, or configured addresses if unavailable.</summary>
    /// <param name="server">The application server.</param>
    IReadOnlyList<string> GetListeningUrls(IServer server);
}
