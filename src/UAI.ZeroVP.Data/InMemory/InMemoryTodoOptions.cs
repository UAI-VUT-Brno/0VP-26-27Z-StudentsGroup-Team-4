namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Options for the task store, used by both repositories (<see cref="InMemoryTodoRepository"/> and
/// <c>SharedJsonFileTodoRepository</c>). Configuration section <c>Todo</c>; can be overridden in containers
/// via environment variables, e.g. <c>Todo__SeedSampleData=false</c>.
/// </summary>
public sealed class InMemoryTodoOptions
{
    /// <summary>Configuration section name in <c>appsettings.json</c>.</summary>
    public const string SectionName = "Todo";

    /// <summary>
    /// Seed the repository with sample tasks on startup. The default is <c>true</c>, so a repository created
    /// without options (for example <c>new InMemoryTodoRepository()</c>) starts with sample tasks; the
    /// application turns seeding off in <c>appsettings.json</c> and on in <c>appsettings.Development.json</c>.
    /// </summary>
    public bool SeedSampleData { get; set; } = true;
}
