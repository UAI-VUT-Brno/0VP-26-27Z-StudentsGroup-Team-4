using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>HTTP-level validation and round-trip tests for due-date timestamps when creating and updating tasks.</summary>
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

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Create_WithDueAtUtcOffset_StoresItNormalizedToUtc()
    {
        using var response = await _client.PostAsync(
            "/api/todos",
            Json("""{"title":"Task with deadline","dueAtUtc":"2026-11-02T10:00:00+01:00"}"""));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero), created.DueAtUtc);
        Assert.Equal(TimeSpan.Zero, created.DueAtUtc!.Value.Offset);

        var fetched = await _client.GetFromJsonAsync<TodoItemDto>($"/api/todos/{created.Id}", JsonOptions);
        Assert.Equal(created.DueAtUtc, fetched!.DueAtUtc);
    }

    [Fact]
    public async Task Create_WithoutDueAtUtc_HasNoDueDate()
    {
        using var response = await _client.PostAsync("/api/todos", Json("""{"title":"No deadline"}"""));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.Null(created!.DueAtUtc);
    }

    [Fact]
    public async Task Create_OffsetlessDueAtUtc_Returns400ValidationProblemDetails()
    {
        using var response = await _client.PostAsync(
            "/api/todos",
            Json("""{"title":"Task","dueAtUtc":"2026-11-02T09:00:00"}"""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errorKeys = problem.RootElement.GetProperty("errors").EnumerateObject().Select(property => property.Name).ToList();
        Assert.Contains(errorKeys, key => key.Contains("dueAtUtc", StringComparison.OrdinalIgnoreCase));

        // Only the field that failed is reported, not an extra "The request field is required."
        Assert.Single(errorKeys);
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

        var body = $$"""{"title":"Updated task","version":{{created.Version}},"dueAtUtc":"2026-11-02T09:00:00"}""";
        using var response = await _client.PutAsync($"/api/todos/{created.Id}", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors));
        var errorKeys = errors.EnumerateObject().Select(property => property.Name).ToList();
        Assert.Contains(errorKeys, key => key.Contains("dueAtUtc", StringComparison.OrdinalIgnoreCase));
        Assert.Single(errorKeys);
    }

    [Fact]
    public async Task Update_WithNonZeroOffsetAndGetRoundTrip_NormalizesToUtcAndPreservesValue()
    {
        using var createdResponse = await _client.PostAsJsonAsync(
            "/api/todos",
            new CreateTodoItemRequest { Title = "Offset task" },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(created);

        var expectedUtc = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
        var offsetBody = $$"""{"title":"Updated task","version":{{created.Version}},"dueAtUtc":"2026-11-02T11:00:00+02:00"}""";
        using var updateResponse = await _client.PutAsync($"/api/todos/{created.Id}", Json(offsetBody));

        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(expectedUtc, updated.DueAtUtc);
        Assert.Equal(TimeSpan.Zero, updated.DueAtUtc!.Value.Offset);

        var fetched = await _client.GetFromJsonAsync<TodoItemDto>($"/api/todos/{created.Id}", JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal(expectedUtc, fetched.DueAtUtc);

        using var roundTripResponse = await _client.PutAsJsonAsync(
            $"/api/todos/{created.Id}",
            new UpdateTodoItemRequest
            {
                Title = fetched.Title,
                Description = fetched.Description,
                Priority = fetched.Priority,
                IsCompleted = fetched.IsCompleted,
                UserId = fetched.UserId,
                DueAtUtc = fetched.DueAtUtc,
                Version = fetched.Version
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, roundTripResponse.StatusCode);
        var roundTripped = await roundTripResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal(expectedUtc, roundTripped.DueAtUtc);
    }

    [Fact]
    public async Task Update_WithOmittedDueAtUtc_ClearsExistingDueDate()
    {
        using var createdResponse = await _client.PostAsJsonAsync(
            "/api/todos",
            new CreateTodoItemRequest { Title = "Omitted due date task" },
            JsonOptions);
        var created = await createdResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(created);

        var withDueDate = $$"""{"title":"With due date","version":{{created.Version}},"dueAtUtc":"2026-11-02T09:00:00Z"}""";
        using var setResponse = await _client.PutAsync($"/api/todos/{created.Id}", Json(withDueDate));
        var afterSet = await setResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(afterSet);
        Assert.NotNull(afterSet.DueAtUtc);

        var omittedBody = $$"""{"title":"Cleared by omission","version":{{afterSet.Version}}}""";
        using var clearResponse = await _client.PutAsync($"/api/todos/{created.Id}", Json(omittedBody));

        Assert.Equal(HttpStatusCode.OK, clearResponse.StatusCode);
        var cleared = await clearResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(cleared);
        Assert.Null(cleared.DueAtUtc);

        var fetched = await _client.GetFromJsonAsync<TodoItemDto>($"/api/todos/{created.Id}", JsonOptions);
        Assert.Null(fetched!.DueAtUtc);
    }

    [Fact]
    public async Task Update_WithExplicitNullDueAtUtc_ClearsExistingDueDate()
    {
        using var createdResponse = await _client.PostAsJsonAsync(
            "/api/todos",
            new CreateTodoItemRequest { Title = "Null due date task" },
            JsonOptions);
        var created = await createdResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(created);

        var withDueDate = $$"""{"title":"With due date","version":{{created.Version}},"dueAtUtc":"2026-11-02T09:00:00Z"}""";
        using var setResponse = await _client.PutAsync($"/api/todos/{created.Id}", Json(withDueDate));
        var afterSet = await setResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(afterSet);
        Assert.NotNull(afterSet.DueAtUtc);

        var nullBody = $$"""{"title":"Cleared by null","version":{{afterSet.Version}},"dueAtUtc":null}""";
        using var clearResponse = await _client.PutAsync($"/api/todos/{created.Id}", Json(nullBody));

        Assert.Equal(HttpStatusCode.OK, clearResponse.StatusCode);
        var cleared = await clearResponse.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions);
        Assert.NotNull(cleared);
        Assert.Null(cleared.DueAtUtc);

        var fetched = await _client.GetFromJsonAsync<TodoItemDto>($"/api/todos/{created.Id}", JsonOptions);
        Assert.Null(fetched!.DueAtUtc);
    }
}
