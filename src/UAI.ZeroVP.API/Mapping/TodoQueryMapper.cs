using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Translates the optional request arguments of the HTTP endpoint and the MCP tool
/// (a nullable <c>isCompleted</c> flag and an optional user) into a data-layer <see cref="TodoQuery"/>.
/// The public contracts keep the nullable flag; the flag does not leak any further than this class.
/// </summary>
internal static class TodoQueryMapper
{
    /// <summary>Creates the query: <c>null</c> flag = all tasks, <c>true</c> = completed only, <c>false</c> = open only.</summary>
    internal static TodoQuery Create(bool? isCompleted, string? userId) =>
        new(ToCompletionStatus(isCompleted), userId);

    private static TodoCompletionStatus ToCompletionStatus(bool? isCompleted) =>
        isCompleted switch
        {
            true => TodoCompletionStatus.Completed,
            false => TodoCompletionStatus.Incomplete,
            null => TodoCompletionStatus.All
        };
}
