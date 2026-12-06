namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>Thrown when a task identifier is already present in the repository.</summary>
public sealed class TodoAlreadyExistsException : InvalidOperationException
{
    /// <summary>Creates an exception for the duplicate task identifier.</summary>
    /// <param name="todoId">Identifier that already exists.</param>
    public TodoAlreadyExistsException(Guid todoId)
        : base($"A task with id {todoId} already exists.")
    {
        TodoId = todoId;
    }

    /// <summary>Gets the task identifier that already exists.</summary>
    public Guid TodoId { get; }
}
