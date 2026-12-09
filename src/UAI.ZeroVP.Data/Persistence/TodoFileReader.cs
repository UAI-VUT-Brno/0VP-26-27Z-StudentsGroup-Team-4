using System.Text.Json;
using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>Result of reading the task storage file.</summary>
/// <param name="Items">Valid tasks in file order.</param>
/// <param name="SkippedNullEntries">Number of <c>null</c> entries in the JSON array that were skipped.</param>
internal sealed record TodoFileContent(IReadOnlyList<TodoItem> Items, int SkippedNullEntries);

/// <summary>
/// Reads and validates the task storage file. Both repositories use it, so the snapshot mode and
/// the shared mode accept exactly the same content:
/// <list type="bullet">
/// <item>a missing file means "no file yet" (<see cref="ReadAsync"/> returns <c>null</c>),</item>
/// <item>an empty or whitespace-only file is corrupted: the application always writes at least <c>[]</c>
/// (atomically, through a temporary file), so such a file was truncated or replaced from outside and
/// may have held tasks,</item>
/// <item><c>null</c> entries inside the array are skipped (no data is lost),</item>
/// <item>anything else that is not a valid array of valid tasks throws <see cref="TodoStorageCorruptedException"/>.</item>
/// </list>
/// </summary>
internal static class TodoFileReader
{
    /// <summary>Reads the file, or returns <c>null</c> when it (or its directory) does not exist.</summary>
    /// <exception cref="TodoStorageCorruptedException">The content is not a valid array of valid tasks.</exception>
    internal static async Task<TodoFileContent?> ReadAsync(IFileStorage storage, string path, CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await storage.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        return Parse(json, path);
    }

    /// <summary>Parses and validates file content.</summary>
    /// <exception cref="TodoStorageCorruptedException">The content is not a valid array of valid tasks.</exception>
    internal static TodoFileContent Parse(string json, string path)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new TodoStorageCorruptedException(path, "it is empty (a file without tasks contains []).");
        }

        List<TodoItem?>? loaded;
        try
        {
            loaded = JsonSerializer.Deserialize<List<TodoItem?>>(json, TodoJson.Options);
        }
        catch (JsonException exception)
        {
            throw new TodoStorageCorruptedException(path, $"it is not a valid array of tasks ({exception.Message})", exception);
        }

        if (loaded is null)
        {
            throw new TodoStorageCorruptedException(path, "it contains JSON null instead of an array of tasks.");
        }

        var items = new List<TodoItem>(loaded.Count);
        var ids = new HashSet<Guid>();
        var skipped = 0;

        for (var index = 0; index < loaded.Count; index++)
        {
            var item = loaded[index];
            if (item is null)
            {
                skipped++;
                continue;
            }

            var problem = FindProblem(item, ids);
            if (problem is not null)
            {
                throw new TodoStorageCorruptedException(path, $"the task at index {index} (id {item.Id}) {problem}.");
            }

            items.Add(item);
        }

        return new TodoFileContent(items, skipped);
    }

    // Missing required fields, a null title and unknown priority names are already rejected by the
    // serializer (TodoJson.Options); these checks cover what the JSON schema cannot express.
    private static string? FindProblem(TodoItem item, HashSet<Guid> seenIds)
    {
        if (item.Id == Guid.Empty)
        {
            return "has an empty id";
        }

        if (string.IsNullOrWhiteSpace(item.Title))
        {
            return "has an empty title";
        }

        if (!Enum.IsDefined(item.Priority))
        {
            return $"has unknown priority {(int)item.Priority}";
        }

        if (item.Version < 1)
        {
            return $"has version {item.Version}, but versions start at 1";
        }

        if (!seenIds.Add(item.Id))
        {
            return "has the same id as an earlier task";
        }

        return null;
    }
}
