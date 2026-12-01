namespace UAI.ZeroVP.API.Filtering;

/// <summary>
/// The single place that defines how a <c>userId</c> filter is interpreted, for REST and MCP.
/// </summary>
internal static class UserIdFilter
{
    /// <summary>
    /// REST (<c>?userId=</c>).
    /// <list type="bullet">
    /// <item><description>Key absent from the query string -&gt; <c>null</c>: no filter, tasks of every user.</description></item>
    /// <item><description>
    /// Key present but empty/whitespace-only -&gt; <see cref="string.Empty"/>, which matches nothing
    /// (stored user IDs are never empty). ASP.NET Core binds an empty <c>?userId=</c> to <c>null</c>,
    /// which would otherwise silently mean "no filter".
    /// </description></item>
    /// <item><description>Any other value is trimmed, so <c>?userId=%20anna%20</c> matches <c>anna</c>.</description></item>
    /// </list>
    /// </summary>
    internal static string? FromQuery(string? userId, HttpRequest? request)
    {
        if (userId is null)
        {
            return request?.Query.ContainsKey("userId") == true ? string.Empty : null;
        }

        return userId.Trim();
    }

    /// <summary>
    /// MCP tool argument. MCP clients often send <c>""</c> for an unset optional parameter, so a
    /// null, empty or whitespace-only value means "not provided" (no filter, tasks of every user).
    /// Any other value is trimmed.
    /// </summary>
    internal static string? FromOptionalArgument(string? userId) =>
        string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
}
