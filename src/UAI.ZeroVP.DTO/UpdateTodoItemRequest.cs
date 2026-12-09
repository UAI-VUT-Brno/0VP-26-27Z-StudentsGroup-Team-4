using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace UAI.ZeroVP.DTO;

/// <summary>
/// Input for a full task update (HTTP PUT /api/todos/{id}).
/// This is a full update - omitted optional values are overwritten with defaults.
/// </summary>
public sealed record UpdateTodoItemRequest
{
    /// <summary>
    /// Short task title. Required, 1-200 characters.
    /// <para>
    /// Intentionally without the <c>required</c> keyword for the same reason as
    /// <see cref="CreateTodoItemRequest.Title"/>.
    /// </para>
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Task title is required.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Title must be 1 to 200 characters long.")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Optional description, at most 1000 characters.</summary>
    [StringLength(1000, ErrorMessage = "Description must be at most 1000 characters long.")]
    public string? Description { get; init; }

    /// <summary>
    /// Task priority. This is a full update: omitting the field sets <see cref="TodoPriority.Normal"/>,
    /// it does not keep the current priority.
    /// </summary>
    [EnumDataType(typeof(TodoPriority), ErrorMessage = "Invalid priority value.")]
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Whether the task is completed.</summary>
    public bool IsCompleted { get; init; }

    /// <summary>
    /// Optional identifier of the user (name, ID, or e-mail), at most 200 characters.
    /// <para>
    /// This is a full update (see the type summary above): omitting this field or sending an
    /// empty/whitespace-only value clears the assignment (<c>UserId</c> is set to <c>null</c>).
    /// To preserve an existing assignment, send its current value again.
    /// </para>
    /// </summary>
    [StringLength(200, ErrorMessage = "User identifier must be at most 200 characters long.")]
    public string? UserId { get; init; }

    /// <summary>
    /// Optional task due date and time. This is a full update: omitting the field or sending
    /// <c>null</c> clears the existing due date. A supplied timestamp must include an explicit
    /// offset (for example <c>Z</c> or <c>+02:00</c>) and is normalized to UTC by the API.
    /// </summary>
    [JsonConverter(typeof(ExplicitOffsetDateTimeOffsetJsonConverter))]
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>
    /// Task version last read by the client (<see cref="TodoItemDto.Version"/>) and unchanged since.
    /// Used for optimistic concurrency: if it differs from the stored version, the API returns
    /// <c>409 Conflict</c> and changes nothing instead of silently overwriting someone else's update
    /// (0VP-T4-F13).
    /// <para>
    /// Typed as <c>int?</c> so an omitted field (reported as <c>400</c> by
    /// <see cref="RequiredAttribute"/>) can be distinguished from an invalid value of 0 or less.
    /// </para>
    /// </summary>
    [Required(ErrorMessage = "Task version (version) is required.")]
    [Range(1, int.MaxValue, ErrorMessage = "Task version (version) must be a positive number.")]
    public int? Version { get; init; }
}
