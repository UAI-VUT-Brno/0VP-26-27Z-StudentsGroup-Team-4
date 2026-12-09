using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using UAI.ZeroVP.Tests.Logging; // Required for LogTestHelpers.

namespace UAI.ZeroVP.Tests;

/// <summary>
/// Media types of API responses: data is served as <c>application/json</c>, errors as RFC 9457
/// <c>application/problem+json</c>. A controller-level <c>[Produces("application/json")]</c> would
/// silently turn every error into plain <c>application/json</c>; these tests keep that from coming back.
/// </summary>
public class ResponseContentTypeApiTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
{
    private readonly TempDir _logs = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public ResponseContentTypeApiTests(WebApplicationFactory<Program> factory)
    {
        // Logs of this test's in-memory server go to its own temp folder, deleted after the test.
        _factory = factory.WithWebHostBuilder(builder => builder.RedirectLogsTo(_logs.FullPath).DisableJsonPersistence());
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        // Factory first (flushes and closes the log file), then the folder.
        _client.Dispose();
        _factory.Dispose();
        _logs.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("/api/todos")]
    [InlineData("/api/todos/overdue")]
    [InlineData("/api/info")]
    public async Task SuccessfulResponse_IsApplicationJson(string url)
    {
        using var response = await _client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task NotFound_IsProblemJson()
    {
        using var response = await _client.GetAsync($"/api/todos/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task InvalidQuery_IsProblemJson()
    {
        using var response = await _client.GetAsync("/api/todos/overdue?asOfUtc=not-a-date");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
