using Microsoft.Extensions.DependencyInjection.Extensions;

namespace UAI.ZeroVP.API.Instances;

/// <summary>DI registration for the instance identity.</summary>
public static class InstanceServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="InstanceIdentity"/> as a singleton. The identity is built lazily on first
    /// resolution from the final configuration, so overrides added after <c>CreateBuilder</c> (e.g. by
    /// a test host) are visible. Repeated calls are no-ops.
    /// </summary>
    public static IServiceCollection AddInstanceIdentity(this IServiceCollection services)
    {
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddSingleton(serviceProvider =>
            InstanceIdentity.FromConfiguration(
                serviceProvider.GetRequiredService<IConfiguration>(),
                timeProvider: serviceProvider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IInstanceIdentity>(serviceProvider =>
            serviceProvider.GetRequiredService<InstanceIdentity>());

        return services;
    }
}
