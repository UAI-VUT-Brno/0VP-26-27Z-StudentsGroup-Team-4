using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>HTTP-level validation tests for due-date timestamps in full task updates.</summary>
public sealed class TodosUpdateDueAtUtcApiTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TempDir _logs = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    /// <summary>Creates an isolated in-memory API host.</summary>
    public TodosUpdateDueAtUtcApiTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
            builder.RedirectLogsTo(_logs.FullPath).DisableJsonPersistence());
        _client = _factory.CreateClient();
    }

    /// <summary>Disposes the host before deleting its log directory.</summary>
    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _logs.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task Update_OffsetlessDueAtUtc_Returns400ValidationProblemDetails()
    {
        using var createdResponse = await _client.PostAsJsonAsync(
            "/api/todos",
            new CreateTodoItemRequest { Title = "Task" },
            JsonOptions);
        var created = await createdResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(created);

        const string body = """
            {"title":"Updated task","version":1,"dueAtUtc":"2026-11-02T09:00:00"}
            """;
        using var response = await _client.PutAsync(
            $"/api/todos/{created.Id}",
            new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors));
        Assert.NotEmpty(errors.EnumerateObject());
    }
}
