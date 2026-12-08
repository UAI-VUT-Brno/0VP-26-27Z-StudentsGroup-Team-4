using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.API.Mapping;

/// <summary>
/// Conversions between data-layer entities and API DTOs.
/// Mapping belongs in the API layer - it is the only layer aware of both sides.
/// </summary>
public static class TodoMapper
{
    /// <summary>Converts an entity to an output DTO (internal fields are omitted).</summary>
    public static TodoItemDto ToDto(this TodoItem entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new TodoItemDto
        {
            Id = entity.Id,
            Title = entity.Title,
            Description = entity.Description,
            Priority = entity.Priority,
            IsCompleted = entity.IsCompleted,
            CreatedAtUtc = entity.CreatedAtUtc,
            CompletedAtUtc = entity.CompletedAtUtc,
            UserId = entity.UserId,
            DueAtUtc = entity.DueAtUtc,
            Version = entity.Version
        };
    }

    /// <summary>Creates a new entity from a task creation request.</summary>
    /// <param name="request">Request body data.</param>
    /// <param name="nowUtc">Current time - passed in from outside for testability.</param>
    public static TodoItem ToEntity(this CreateTodoItemRequest request, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Priority = request.Priority,
            IsCompleted = false,
            CreatedAtUtc = nowUtc,
            CompletedAtUtc = null,
            UpdatedAtUtc = nowUtc,
            DueAtUtc = request.DueAtUtc?.ToUniversalTime(),
            UserId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId.Trim()
        };
    }

    /// <summary>
    /// Creates the entities of a weekly sequence: the first occurrence plus
    /// <see cref="CreateWeeklyTodoItemsRequest.RepeatCount"/> more, each exactly seven days
    /// after the previous one. The result is in chronological order.
    /// <para>
    /// Every occurrence is a separate, regular task with its own <c>Id</c> and due date.
    /// Title, description, priority and owner (<c>UserId</c>) are copied (trimmed as for a single
    /// task; a blank owner becomes <c>null</c>) and every occurrence starts incomplete. All occurrences
    /// share the same creation time.
    /// </para>
    /// <para>
    /// The first due date is normalized to UTC and the calculation is plain UTC arithmetic
    /// (adds 7 x 24 hours), so it is not affected by daylight saving time or the server time zone.
    /// </para>
    /// </summary>
    /// <param name="request">Validated request; <c>FirstDueAtUtc</c> must be set.</param>
    /// <param name="nowUtc">Current time - passed in from outside for testability.</param>
    public static IReadOnlyList<TodoItem> ToEntities(this CreateWeeklyTodoItemsRequest request, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);

        var firstDueAtUtc = request.FirstDueAtUtc?.ToUniversalTime()
            ?? throw new ArgumentException("FirstDueAtUtc must be set.", nameof(request));

        var title = request.Title.Trim();
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var userId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId.Trim();

        var occurrences = new List<TodoItem>(request.RepeatCount + 1);
        for (var index = 0; index <= request.RepeatCount; index++)
        {
            occurrences.Add(new TodoItem
            {
                Id = Guid.NewGuid(),
                Title = title,
                Description = description,
                Priority = request.Priority,
                IsCompleted = false,
                CreatedAtUtc = nowUtc,
                CompletedAtUtc = null,
                DueAtUtc = firstDueAtUtc.AddDays(CreateWeeklyTodoItemsRequest.DaysBetweenOccurrences * index),
                UpdatedAtUtc = nowUtc,
                UserId = userId
            });
        }

        return occurrences;
    }

    /// <summary>
    /// Applies update request values onto an existing entity.
    /// Keeps <c>CompletedAtUtc</c> synchronized with the completion flag.
    /// The optional <c>DueAtUtc</c> is normalized to UTC; omitting it clears the due date because
    /// this is a full update.
    /// </summary>
    public static void ApplyTo(this UpdateTodoItemRequest request, TodoItem entity, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(entity);

        entity.Title = request.Title.Trim();
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.Priority = request.Priority;
        // Full update (see UpdateTodoItemRequest.UserId's XML doc): a missing or blank UserId
        // clears the assignment instead of keeping the old one, same as Description above -
        // the request body is the new truth, not a patch (0VP-T4-F13).
        entity.UserId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId.Trim();
        entity.DueAtUtc = request.DueAtUtc?.ToUniversalTime();
        entity.SetCompletionState(request.IsCompleted, nowUtc);
        entity.UpdatedAtUtc = nowUtc;
    }

    /// <summary>Sets the completion flag and updates the completion timestamp accordingly.</summary>
    public static void SetCompletionState(this TodoItem entity, bool isCompleted, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (isCompleted && !entity.IsCompleted)
        {
            entity.CompletedAtUtc = nowUtc;
        }
        else if (!isCompleted)
        {
            entity.CompletedAtUtc = null;
        }

        entity.IsCompleted = isCompleted;
        entity.UpdatedAtUtc = nowUtc;
    }
}
