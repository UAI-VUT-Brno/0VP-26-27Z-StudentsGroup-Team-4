namespace UAI.ZeroVP.API.Filtering;

/// <summary>
/// Defines how an optional <c>userId</c> argument is interpreted for MCP tools.
/// </summary>
internal static class UserIdFilter
{
    /// <summary>
    /// MCP tool argument. MCP clients often send <c>""</c> for an unset optional parameter, so a
    /// null, empty or whitespace-only value means "not provided" (no filter, tasks of every user).
    /// Any other value is trimmed.
    /// </summary>
    internal static string? FromOptionalArgument(string? userId) =>
        string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
}
