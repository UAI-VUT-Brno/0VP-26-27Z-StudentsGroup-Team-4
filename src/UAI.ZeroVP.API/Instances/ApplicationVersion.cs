using System.Reflection;

namespace UAI.ZeroVP.API.Instances;

/// <summary>Version of the running API, shown in <c>GET /api/info</c> and in the startup log message.</summary>
internal static class ApplicationVersion
{
    /// <summary>
    /// The informational version of the API assembly (for example <c>1.0.0+&lt;commit&gt;</c>),
    /// or <c>unknown</c> when the attribute is missing.
    /// </summary>
    public static string Current { get; } =
        typeof(ApplicationVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
}
