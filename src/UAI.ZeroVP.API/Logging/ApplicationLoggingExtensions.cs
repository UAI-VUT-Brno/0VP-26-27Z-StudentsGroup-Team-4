using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UAI.ZeroVP.API.Instances;

namespace UAI.ZeroVP.API.Logging;

/// <summary>Registers persistent application logging - the single entry point called by <c>Program.cs</c>.</summary>
public static class ApplicationLoggingExtensions
{
    /// <summary>
    /// Enables file logging (section <c>FileLogging</c>), request logging
    /// (section <c>RequestLogging</c>), and application lifecycle logging, and registers the instance
    /// identity the log file name is derived from. Console logging remains unchanged.
    /// </summary>
    public static WebApplicationBuilder AddApplicationLogging(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<RequestLoggingOptions>()
            .Bind(builder.Configuration.GetSection(RequestLoggingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddOptions<FileLoggingOptions>()
            .Bind(builder.Configuration.GetSection(FileLoggingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton<ApplicationLifecycleLogger>();
        builder.Services.AddSingleton<IApplicationLifecycleLogger>(serviceProvider =>
            serviceProvider.GetRequiredService<ApplicationLifecycleLogger>());

        // Instance ID is needed when creating the provider (for the log file name).
        builder.Services.AddInstanceIdentity();

        var contentRoot = builder.Environment.ContentRootPath;

        // Registered via factory (not a prebuilt instance) so the container calls Dispose on
        // shutdown and flushes the queue to disk. All settings, including FileLogging:Enabled,
        // are read here from the final configuration so overrides added later (such as
        // ConfigureAppConfiguration in tests or hosting) take effect. Instance ID sets the file name.
        builder.Services.AddSingleton<ILoggerProvider>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<FileLoggingOptions>>().Value;

            if (!options.Enabled)
            {
                return NullLoggerProvider.Instance;
            }

            var instance = serviceProvider.GetRequiredService<IInstanceIdentity>();

            // The application's single clock (Program.cs): log timestamps and daily file names follow it.
            return new JsonFileLoggerProvider(
                options,
                contentRoot,
                serviceProvider.GetRequiredService<TimeProvider>(),
                instance.Id);
        });

        return builder;
    }

    /// <summary>
    /// Adds the HTTP request logging middleware to the pipeline.
    /// Must be registered after <c>UseExceptionHandler()</c>.
    /// </summary>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app) =>
        app.UseMiddleware<RequestLoggingMiddleware>();
}
