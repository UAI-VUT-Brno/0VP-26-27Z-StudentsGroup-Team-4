using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Data.DependencyInjection;

/// <summary>
/// Dependency injection registration for the data layer.
/// </summary>
public static class DataServiceCollectionExtensions
{
    /// <summary>
    /// Registers the task repository and supporting persistence services as singletons:
    /// <see cref="InMemoryTodoRepository"/> (optionally with a JSON snapshot on disk), or
    /// <see cref="SharedJsonFileTodoRepository"/> when <c>JsonPersistence:Shared=true</c>.
    /// </summary>
    public static IServiceCollection AddTodoData(
        this IServiceCollection services,
        Action<InMemoryTodoOptions>? configureTodo = null,
        Action<JsonPersistenceOptions>? configurePersistence = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<InMemoryTodoOptions>()
            .Configure(options => configureTodo?.Invoke(options))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<InMemoryTodoOptions>(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<InMemoryTodoOptions>>().Value);

        services.AddOptions<JsonPersistenceOptions>()
            .Configure(options => configurePersistence?.Invoke(options))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<JsonPersistenceOptions>(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<JsonPersistenceOptions>>().Value);

        services.AddSingleton<IFileStorage, PhysicalFileStorage>();
        services.AddSingleton<TodoStorageDescriptor>(sp => TodoStorageDescriptor.From(sp.GetRequiredService<JsonPersistenceOptions>()));

        services.AddSingleton<ITodoRepository>(sp =>
        {
            var persistenceOptions = sp.GetRequiredService<JsonPersistenceOptions>();

            // Shared mode: the file is the source of truth across instances. Otherwise use the
            // in-memory store that loads at startup and saves on shutdown.
            if (persistenceOptions.Enabled && persistenceOptions.Shared)
            {
                return new SharedJsonFileTodoRepository(
                    persistenceOptions,
                    sp.GetRequiredService<InMemoryTodoOptions>(),
                    sp.GetService<TimeProvider>(),
                    sp.GetService<ILogger<SharedJsonFileTodoRepository>>(),
                    sp.GetRequiredService<IFileStorage>());
            }

            return new InMemoryTodoRepository(
                sp.GetRequiredService<InMemoryTodoOptions>(),
                sp.GetService<TimeProvider>(),
                sp.GetRequiredService<IFileStorage>(),
                persistenceOptions,
                sp.GetService<ILogger<InMemoryTodoRepository>>());
        });

        return services;
    }
}
