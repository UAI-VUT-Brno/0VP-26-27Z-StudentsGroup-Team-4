using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.OpenApi;
using UAI.ZeroVP.API.ErrorHandling;
using UAI.ZeroVP.API.HealthChecks;
using UAI.ZeroVP.API.HostedServices;
using UAI.ZeroVP.API.Instances;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.API.Mcp;
using UAI.ZeroVP.Data.DependencyInjection;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.DTO;

var builder = WebApplication.CreateBuilder(args);

// The single clock of the application; registered first so no other registration adds its own.
builder.Services.AddSingleton(TimeProvider.System);

// --- Logging and instance identity ----------------------------------------

// Also registers the instance identity: instance ID (Instance__Id) and address come from configuration,
// the port is set via ASPNETCORE_URLS / --urls, allowing multiple instances side by side.
// Exposed by GET /api/info; see README.
builder.AddApplicationLogging();

// --- Services -------------------------------------------------------------
builder.Services.AddControllers(options =>
    {
        options.Filters.Add<TodoStorageExceptionFilter>();

        // Without this, MVC treats every non-nullable [FromBody] parameter as [Required]. When one field of
        // the body cannot be converted (e.g. dueAtUtc without an offset), the body becomes null and the
        // client would get an extra, misleading "The request field is required." next to the real error.
        // An empty or missing body is still rejected by the body binder itself.
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddProblemDetails();

// Data layer: in-memory store with a JSON snapshot, or a shared JSON file (JsonPersistence:Shared=true).
// A relative file path is resolved against the content root, like the log directory, so the data
// does not end up in a different folder depending on where the process was started from.
builder.Services.AddTodoData(
    configureTodo: options =>
        builder.Configuration.GetSection(InMemoryTodoOptions.SectionName).Bind(options),
    configurePersistence: options =>
    {
        builder.Configuration.GetSection(JsonPersistenceOptions.SectionName).Bind(options);

        if (!string.IsNullOrWhiteSpace(options.FilePath))
        {
            options.FilePath = Path.GetFullPath(options.FilePath, builder.Environment.ContentRootPath);
        }
    });

builder.Services.AddHostedService<TodoPersistenceHostedService>();

builder.Services.AddHealthChecks()
    .AddCheck<JsonPersistenceDirectoryHealthCheck>("json-persistence-directory")
    .AddCheck<SharedStorageFileHealthCheck>("shared-storage-file");

// Read-only MCP server (tools list_todos and get_todo). The endpoint is mapped below only when Mcp:Enabled=true.
// Local development only: it has no authentication, see docs/mcp.md.
builder.Services.AddTodoMcpServer();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info = new OpenApiInfo
        {
            Title = "UAI.ZeroVP - ToDo API",
            Version = "v1",
            Description = "Sample ToDo API with JSON file persistence."
        };

        return Task.CompletedTask;
    });

    options.AddSchemaTransformer((schema, context, cancellationToken) =>
    {
        var type = context.JsonTypeInfo.Type;

        if (type == typeof(CreateTodoItemRequest))
        {
            schema.Examples = new List<JsonNode>
            {
                new JsonObject
                {
                    ["title"] = "Write Dockerfile",
                    ["description"] = "Prepare a Dockerfile for the ToDo API.",
                    ["priority"] = "High",
                    ["userId"] = "anna",
                    ["dueAtUtc"] = "2026-10-09T09:00:00+00:00"
                }
            };
        }
        else if (type == typeof(UpdateTodoItemRequest))
        {
            schema.Examples = new List<JsonNode>
            {
                new JsonObject
                {
                    ["title"] = "Write Dockerfile",
                    ["description"] = "Prepare a Dockerfile for the ToDo API.",
                    ["priority"] = "Normal",
                    ["isCompleted"] = false,
                    ["userId"] = "anna",
                    ["dueAtUtc"] = "2026-10-09T09:00:00+00:00",
                    ["version"] = 1
                }
            };
        }
        else if (type == typeof(CreateWeeklyTodoItemsRequest))
        {
            schema.Examples = new List<JsonNode>
            {
                new JsonObject
                {
                    ["title"] = "Weekly status report",
                    ["description"] = "Send the status report to the team.",
                    ["priority"] = "Normal",
                    ["userId"] = "anna",
                    ["firstDueAtUtc"] = "2026-11-02T09:00:00+00:00",
                    ["repeatCount"] = 3
                }
            };
        }
        else if (type == typeof(TodoItemDto))
        {
            schema.Examples = new List<JsonNode>
            {
                new JsonObject
                {
                    ["id"] = "3fa85f64-5717-4562-b3fc-2c963f66afa6",
                    ["title"] = "Write Dockerfile",
                    ["description"] = "Prepare a Dockerfile for the ToDo API.",
                    ["priority"] = "High",
                    ["isCompleted"] = false,
                    ["createdAtUtc"] = "2026-10-07T08:18:26+00:00",
                    ["completedAtUtc"] = null,
                    ["userId"] = "anna",
                    ["dueAtUtc"] = "2026-10-09T09:00:00+00:00",
                    ["version"] = 1
                }
            };
        }

        return Task.CompletedTask;
    });
});

WebApplication? app = null;
IApplicationLifecycleLogger? lifecycle = null;
var exitCode = 0;

// Everything from Build() on is inside the try block: an invalid FileLogging section fails while the
// logger provider is created (in Build() or at the first logger, e.g. app.Logger below), long before
// StartAsync. HostAbortedException is how WebApplicationFactory and the EF tools stop the entry point
// after the host is built, so it must pass through.
try
{
    app = builder.Build();

    var swaggerEnabled = app.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment());

    app.UseExceptionHandler();
    app.UseRequestLogging();
    app.UseStatusCodePages();

    if (swaggerEnabled)
    {
        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "UAI.ZeroVP - ToDo API v1");
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "UAI.ZeroVP - ToDo API";
        });
    }

    app.MapHealthChecks("/health");
    app.MapControllers();
    app.MapTodoMcpServer();

    app.MapGet("/", () => Results.Redirect(swaggerEnabled ? "/swagger" : "/api/todos"))
       .ExcludeFromDescription();

    // Make sure the instance identity exists before the server starts. It records the start time used
    // for the uptime in GET /api/info; with file logging on it was already created together with the
    // logger provider (it names the log file), otherwise it is created here.
    _ = app.Services.GetRequiredService<IInstanceIdentity>();
    lifecycle = app.Services.GetRequiredService<IApplicationLifecycleLogger>();
    lifecycle.LogStarting();

    await app.StartAsync();
    await app.WaitForShutdownAsync();
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    if (lifecycle is not null)
    {
        lifecycle.LogFailed(exception);
    }
    else
    {
        // Logging itself could not be set up (typically invalid FileLogging options), so stderr is the
        // only place left to report the failure.
        await Console.Error.WriteLineAsync($"Application failed to start: {exception}");
    }

    exitCode = 1;
}

if (app is not null)
{
    await app.DisposeAsync();
}

return exitCode;
