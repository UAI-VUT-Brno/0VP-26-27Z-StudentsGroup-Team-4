namespace UAI.ZeroVP.DTO;

/// <summary>
/// Information about a running API instance.
/// In Docker lessons it helps identify which container replica handled a request
/// and shows that each has its own memory (and task count) when storage is not shared.
/// </summary>
public sealed record InstanceInfoDto
{
    /// <summary>Machine name - inside a container this corresponds to its hostname (shortened container ID).</summary>
    public required string MachineName { get; init; }

    /// <summary>ASP.NET Core environment name (Development / Production / ...).</summary>
    public required string Environment { get; init; }

    /// <summary>API assembly version.</summary>
    public required string Version { get; init; }

    /// <summary>Current UTC time of the instance.</summary>
    public required DateTimeOffset UtcNow { get; init; }

    /// <summary>Time since this instance started - resets after a process or container restart.</summary>
    public required TimeSpan Uptime { get; init; }

    /// <summary>
    /// Number of tasks this instance sees: its own memory, or the whole shared file when storage is shared
    /// (then all instances report the same number).
    /// </summary>
    public required int TodoCount { get; init; }

    /// <summary>
    /// Instance identifier. Configured via <c>Instance__Id</c>; otherwise derived
    /// from machine name and port, e.g. <c>PC-5258</c>. Distinguishes concurrent instances.
    /// </summary>
    public required string InstanceId { get; init; }

    /// <summary>Addresses on which the instance is listening (e.g. <c>http://localhost:5258</c>).</summary>
    public required IReadOnlyList<string> Urls { get; init; }

    /// <summary>Port of the first address in <see cref="Urls"/>; <c>null</c> if it cannot be determined.</summary>
    public int? Port { get; init; }

    /// <summary>
    /// Storage backend used by the instance (type, shared flag, file path; no secrets).
    /// Instances with identical <c>storage.location</c> and <c>storage.shared</c> = <c>true</c> see the same data.
    /// </summary>
    public StorageInfoDto? Storage { get; init; }
}
