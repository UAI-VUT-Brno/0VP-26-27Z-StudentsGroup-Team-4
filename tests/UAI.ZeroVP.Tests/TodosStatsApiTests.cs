using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>
/// HTTP-level tests of GET /api/todos/stats on the real application (in-memory test server):
/// routing next to <c>{id:guid}</c>, the JSON shape, the counts and the <c>userId</c> filter.
/// </summary>
public class TodosStatsApiTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
{
    private const string Url = "/api/todos";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TempDir _logs = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public TodosStatsApiTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.RedirectLogsTo(_logs.FullPath).DisableJsonPersistence());
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _logs.Dispose();
        GC.SuppressFinalize(this);
    }

    // Unique user ids keep the tests independent of the sample data the application starts with.
    private static string NewUserId(string name) => $"{name}-{Guid.NewGuid():N}";

    private async Task CreateTaskAsync(string title, string? userId, bool complete = false)
    {
        using var created = await _client.PostAsJsonAsync(Url, new { title, userId }, JsonOptions);
        created.EnsureSuccessStatusCode();
        var task = (await created.Content.ReadFromJsonAsync<TodoItemDto>(JsonOptions))!;

        if (complete)
        {
            using var completed = await _client.PostAsync($"{Url}/{task.Id}/complete", content: null);
            completed.EnsureSuccessStatusCode();
        }
    }

    private async Task<TodoStatsDto> GetStatsAsync(string query)
    {
        using var response = await _client.GetAsync($"{Url}/stats{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TodoStatsDto>(JsonOptions))!;
    }

    [Fact]
    public async Task GetStats_Returns200WithCamelCaseCountProperties()
    {
        using var response = await _client.GetAsync($"{Url}/stats");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Number, root.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Number, root.GetProperty("completed").ValueKind);
        Assert.Equal(JsonValueKind.Number, root.GetProperty("open").ValueKind);
    }

    [Fact]
    public async Task GetStats_WithoutUserId_MatchesStoredTasks()
    {
        await CreateTaskAsync("Open", NewUserId("anna"));
        await CreateTaskAsync("Done", NewUserId("petr"), complete: true);

        using var listResponse = await _client.GetAsync(Url);
        listResponse.EnsureSuccessStatusCode();
        var all = (await listResponse.Content.ReadFromJsonAsync<List<TodoItemDto>>(JsonOptions))!;

        var stats = await GetStatsAsync(string.Empty);

        Assert.Equal(all.Count, stats.Total);
        Assert.Equal(all.Count(task => task.IsCompleted), stats.Completed);
        Assert.Equal(all.Count(task => !task.IsCompleted), stats.Open);
    }

    [Fact]
    public async Task GetStats_WithUserId_CountsOnlyThatUsersTasks()
    {
        var anna = NewUserId("anna");
        await CreateTaskAsync("Anna done", anna, complete: true);
        await CreateTaskAsync("Anna open 1", anna);
        await CreateTaskAsync("Anna open 2", anna);
        await CreateTaskAsync("Petr done", NewUserId("petr"), complete: true);
        await CreateTaskAsync("Nobody open", userId: null);

        var stats = await GetStatsAsync($"?userId={anna}");

        Assert.Equal(3, stats.Total);
        Assert.Equal(1, stats.Completed);
        Assert.Equal(2, stats.Open);
    }

    [Fact]
    public async Task GetStats_UserIdIsTrimmedAndCaseInsensitive()
    {
        var anna = NewUserId("anna");
        await CreateTaskAsync("Anna done", anna, complete: true);

        var stats = await GetStatsAsync($"?userId=%20{anna.ToUpperInvariant()}%20");

        Assert.Equal(1, stats.Total);
        Assert.Equal(1, stats.Completed);
        Assert.Equal(0, stats.Open);
    }

    [Fact]
    public async Task GetStats_UnknownUserId_ReturnsZeros()
    {
        await CreateTaskAsync("Someone's task", NewUserId("anna"));

        var stats = await GetStatsAsync($"?userId={NewUserId("nobody")}");

        Assert.Equal(0, stats.Total);
        Assert.Equal(0, stats.Completed);
        Assert.Equal(0, stats.Open);
    }

    [Fact]
    public async Task GetStats_EmptyUserId_ReturnsZeros()
    {
        await CreateTaskAsync("Task without owner", userId: null);

        var stats = await GetStatsAsync("?userId=");

        Assert.Equal(0, stats.Total);
        Assert.Equal(0, stats.Completed);
        Assert.Equal(0, stats.Open);
    }

    [Fact]
    public async Task GetById_WithGuid_StillRoutesToDetailNextToStats()
    {
        using var response = await _client.GetAsync($"{Url}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
