namespace UAI.ZeroVP.DTO;

/// <summary>
/// Summary counts of tasks returned by <c>GET /api/todos/stats</c>, optionally restricted to one user.
/// <see cref="Open"/> is always <see cref="Total"/> minus <see cref="Completed"/>.
/// </summary>
public sealed record TodoStatsDto
{
    /// <summary>Number of all matching tasks.</summary>
    public int Total { get; init; }

    /// <summary>Number of matching tasks that are completed.</summary>
    public int Completed { get; init; }

    /// <summary>Number of matching tasks that are not completed yet.</summary>
    public int Open { get; init; }
}
