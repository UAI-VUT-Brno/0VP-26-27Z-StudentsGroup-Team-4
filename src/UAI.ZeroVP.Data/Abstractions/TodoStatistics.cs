namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Task counts computed by <see cref="ITodoRepository.GetStatisticsAsync"/> inside the storage.
/// </summary>
/// <param name="Total">Number of all matching tasks.</param>
/// <param name="Completed">Number of matching tasks that are completed.</param>
public sealed record TodoStatistics(int Total, int Completed)
{
    /// <summary>Number of matching tasks that are not completed yet.</summary>
    public int Open => Total - Completed;
}
