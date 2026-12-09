using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Logging; // Required for LogTestHelpers.
using Xunit;
using Xunit.Abstractions;
using Microsoft.AspNetCore.Hosting;

namespace UAI.ZeroVP.Tests
{
    [Trait("Category", "Performance")]
    public class FullApiPerformanceTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
    {
        private readonly TempDir _logs = new();
        private readonly WebApplicationFactory<Program> _factory;
        private readonly HttpClient _client;
        private readonly ITestOutputHelper _output;
        private const int MaxResponseTimeMs = 500;

        // The default value of 2500 matches the original requirement. It can be overridden with
        // the PERFORMANCE_CONCURRENT_USERS environment variable if a specific runner cannot
        // meet the 500 ms limit even after parallelizing data preparation.
        // A value that is not a positive number is ignored: zero users would leave no results to measure.
        private static readonly int ConcurrentUsers =
            int.TryParse(Environment.GetEnvironmentVariable("PERFORMANCE_CONCURRENT_USERS"), out var concurrentUsersFromEnv)
                && concurrentUsersFromEnv > 0
                ? concurrentUsersFromEnv
                : 2500;

        // Maximum number of concurrent data preparations (PrepareIdAsync) to avoid
        // overwhelming the storage, especially the file repository.
        private const int MaxConcurrentPreparations = 50;

        public FullApiPerformanceTests(WebApplicationFactory<Program> factory, ITestOutputHelper output)
        {
            // Redirect file output to a dedicated temporary directory so tests do not write logs
            // into the repository; the directory is deleted after the test.
            // Unlike Program.cs defaults, only warnings and errors are logged: Info logs for
            // thousands of requests would dominate the measured latency.
            _factory = factory.WithWebHostBuilder(builder =>
                builder
                    .UseEnvironment("Production")
                    .RedirectLogsTo(_logs.FullPath)
                    .DisableJsonPersistence());
            _client = _factory.CreateClient();

            _output = output;
        }

        public void Dispose()
        {
            // Dispose the factory first (it flushes and closes the log file), then the directory.
            _client.Dispose();
            _factory.Dispose();
            _logs.Dispose();
            GC.SuppressFinalize(this);
        }

        // All endpoints from the issue. The test replaces {id} with the id of a task it creates.
        public static IEnumerable<object[]> AllEndpoints => new List<object[]>
        {
            new object[] { "GET",    "/api/info" },
            new object[] { "GET",    "/api/todos" },
            new object[] { "GET",    "/api/todos/overdue" },
            new object[] { "GET",    "/api/todos/{id}" },
            new object[] { "POST",   "/api/todos" },
            new object[] { "POST",   "/api/todos/repeat" },
            new object[] { "PUT",    "/api/todos/{id}" },
            new object[] { "POST",   "/api/todos/{id}/complete" },
            new object[] { "DELETE", "/api/todos/{id}" },
        };

        // --- 1. SINGLE-USER TESTS ---

        [Theory]
        [MemberData(nameof(AllEndpoints))]
        public async Task SingleUser_Endpoint_ShouldRespondWithinLimit(string method, string uriTemplate)
        {
            var baseline = await GetAllIdsAsync();

            try
            {
                // Warm up with a separate task so the measured task is not consumed (for example, by DELETE).
                var (warmupId, warmupVersion) = await PrepareIdAsync(uriTemplate);
                using (var warmup = BuildRequest(method, uriTemplate, warmupId, warmupVersion))
                {
                    (await _client.SendAsync(warmup)).Dispose();
                }

                var (id, version) = await PrepareIdAsync(uriTemplate);
                using var request = BuildRequest(method, uriTemplate, id, version);

                var stopwatch = Stopwatch.StartNew();
                using var response = await _client.SendAsync(request);
                stopwatch.Stop();

                _output.WriteLine("");
                _output.WriteLine("--- TEST: 1 USER ---");
                _output.WriteLine($"Endpoint:     {method} {uriTemplate}");
                _output.WriteLine($"Response time: {stopwatch.ElapsedMilliseconds} ms");

                LogResult(method, uriTemplate, stopwatch.ElapsedMilliseconds, 1);

                response.EnsureSuccessStatusCode();
                Assert.True(stopwatch.ElapsedMilliseconds <= MaxResponseTimeMs,
                    $"Slow response: {stopwatch.ElapsedMilliseconds} ms.");
            }
            finally
            {
                await CleanupAsync(baseline);
            }
        }

        // --- 2. MULTI-USER LOAD TEST ---

        [Theory]
        [MemberData(nameof(AllEndpoints))]
        public async Task MultiUser_Endpoint_ShouldRespondWithinLimit(string method, string uriTemplate)
        {
            var baseline = await GetAllIdsAsync();

            try
            {
                // Warm-up
                var (warmupId, warmupVersion) = await PrepareIdAsync(uriTemplate);
                using (var warmup = BuildRequest(method, uriTemplate, warmupId, warmupVersion))
                {
                    (await _client.SendAsync(warmup)).Dispose();
                }

                // Prepare data outside the measurement: each user gets a separate task
                // (otherwise, for example, a second DELETE for the same id would return 404).
                // Use SemaphoreSlim to prepare data in parallel instead of sequentially; with a
                // higher ConcurrentUsers value, sequential preparation would take longer than
                // the measured calls and unnecessarily extend the test.
                var ids = await PrepareIdsAsync(uriTemplate, ConcurrentUsers);

                var tasks = new List<Task<long>>();
                var overallStopwatch = Stopwatch.StartNew();

                for (int i = 0; i < ConcurrentUsers; i++)
                {
                    var (id, version) = ids[i];
                    tasks.Add(Task.Run(async () =>
                    {
                        using var request = BuildRequest(method, uriTemplate, id, version);
                        var sw = Stopwatch.StartNew();
                        using var res = await _client.SendAsync(request);
                        sw.Stop();
                        res.EnsureSuccessStatusCode();
                        return sw.ElapsedMilliseconds;
                    }));
                }

                var results = await Task.WhenAll(tasks);
                overallStopwatch.Stop();

                var maxTime = results.Max();
                var avgTime = results.Average();
                var minTime = results.Min();

                _output.WriteLine("");
                _output.WriteLine($"--- LOAD TEST: {ConcurrentUsers} USERS ---");
                _output.WriteLine($"Endpoint:     {method} {uriTemplate}");
                _output.WriteLine($"Total time:   {overallStopwatch.ElapsedMilliseconds} ms (all requests processed)");
                _output.WriteLine($"Fastest:      {minTime} ms");
                _output.WriteLine($"Average:      {avgTime:F1} ms");

                LogResult($"{method} (Max)", uriTemplate, maxTime, ConcurrentUsers);

                Assert.True(maxTime <= MaxResponseTimeMs,
                    $"The API failed under load. The longest request took: {maxTime} ms");
            }
            finally
            {
                await CleanupAsync(baseline);
            }
        }

        // --- HELPER METHODS ---

        // Create a task and return its id and version if the endpoint needs them; otherwise, return null.
        // PUT requires the version: UpdateTodoItemRequest.Version is mandatory for optimistic
        // concurrency (architecture.md §4.1, 0VP-T4-F13), and the server returns 400 without it.
        private async Task<(string? Id, int? Version)> PrepareIdAsync(string uriTemplate)
        {
            if (!uriTemplate.Contains("{id}"))
                return (null, null);

            using var response = await _client.PostAsJsonAsync("/api/todos", CreateBody());
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            return (ReadId(json), ReadVersion(json));
        }

        // Prepare 'count' tasks in parallel (or return 'count' empty pairs if the endpoint does
        // not need an id) and use a semaphore to limit concurrent requests and avoid overwhelming storage.
        private async Task<List<(string? Id, int? Version)>> PrepareIdsAsync(string uriTemplate, int count)
        {
            using var semaphore = new SemaphoreSlim(MaxConcurrentPreparations);
            var tasks = new Task<(string? Id, int? Version)>[count];

            for (int i = 0; i < count; i++)
            {
                tasks[i] = PrepareOneAsync();
            }

            var ids = await Task.WhenAll(tasks);
            return ids.ToList();

            async Task<(string? Id, int? Version)> PrepareOneAsync()
            {
                await semaphore.WaitAsync();
                try
                {
                    return await PrepareIdAsync(uriTemplate);
                }
                finally
                {
                    semaphore.Release();
                }
            }
        }

        private static HttpRequestMessage BuildRequest(string method, string uriTemplate, string? id, int? version = null)
        {
            var uri = id is null ? uriTemplate : uriTemplate.Replace("{id}", id);
            var request = new HttpRequestMessage(new HttpMethod(method), uri);

            // A request body is needed for POST /api/todos (create), POST /api/todos/repeat
            // (create multiple tasks), and PUT (update).
            if (method == "POST" && uriTemplate == "/api/todos")
                request.Content = JsonContent.Create(CreateBody());
            else if (method == "POST" && uriTemplate == "/api/todos/repeat")
                request.Content = JsonContent.Create(CreateWeeklyBody());
            else if (method == "PUT")
                request.Content = JsonContent.Create(UpdateBody(version ?? 1));

            return request;
        }

        private static CreateTodoItemRequest CreateBody() => new()
        {
            Title = "Perf test",
            Description = "Task created by the performance test.",
            Priority = TodoPriority.Normal
        };

        private static CreateWeeklyTodoItemsRequest CreateWeeklyBody() => new()
        {
            Title = "Perf test (repeat)",
            Description = "Tasks created by the performance test through /api/todos/repeat.",
            Priority = TodoPriority.Normal,
            FirstDueAtUtc = DateTimeOffset.UtcNow.AddDays(1),
            RepeatCount = 1
        };

        private static UpdateTodoItemRequest UpdateBody(int version) => new()
        {
            Title = "Perf test (updated)",
            Description = "Task updated by the performance test.",
            Priority = TodoPriority.High,
            IsCompleted = false,
            Version = version
        };

        // The API returns enums as strings, so read the response with JsonDocument rather than TodoItemDto.
        private static string ReadId(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("id").GetString()!;
        }

        private static int ReadVersion(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("version").GetInt32();
        }

        private async Task<HashSet<string>> GetAllIdsAsync()
        {
            using var response = await _client.GetAsync("/api/todos");
            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.EnumerateArray()
                .Select(e => e.GetProperty("id").GetString()!)
                .ToHashSet();
        }

        // Delete tasks created by the test. Otherwise, the task list would grow between tests
        // (the host is shared), and later tests would measure different data.
        private async Task CleanupAsync(HashSet<string> baseline)
        {
            var current = await GetAllIdsAsync();
            foreach (var id in current.Where(id => !baseline.Contains(id)))
            {
                (await _client.DeleteAsync($"/api/todos/{id}")).Dispose();
            }
        }

        private void LogResult(string method, string uri, long elapsedMs, int users)
        {
            string statusIcon = elapsedMs <= MaxResponseTimeMs ? "🟢 PASS" : "🔴 FAIL";
            string userText = users == 1 ? "1 user " : $"{users} users";

            _output.WriteLine($"[{statusIcon}] {method,-12} | {uri,-28} | {elapsedMs,4} ms | {userText}");
        }
    }
}
