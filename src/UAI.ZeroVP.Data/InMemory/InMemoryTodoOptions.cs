namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Options for the task store.
/// Can be overridden in containers via environment variables, e.g. <c>Todo__SeedSampleData=false</c>.
/// </summary>
public sealed class InMemoryTodoOptions
{
    /// <summary>Configuration section name in <c>appsettings.json</c>.</summary>
    public const string SectionName = "Todo";

    /// <summary>Seed the repository with sample tasks on startup.</summary>
    public bool SeedSampleData { get; set; } = true;
}
