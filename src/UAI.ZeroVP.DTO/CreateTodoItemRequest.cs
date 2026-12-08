using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace UAI.ZeroVP.DTO;

/// <summary>
/// Input for creating a new task (HTTP POST /api/todos).
/// Validation attributes are evaluated automatically by ASP.NET Core thanks to <c>[ApiController]</c>.
/// </summary>
public sealed record CreateTodoItemRequest
{
    /// <summary>
    /// Short task title. Required, 1-200 characters.
    /// <para>
    /// Intentionally without the <c>required</c> keyword: that is enforced during JSON deserialization,
    /// so a completely missing field would fail deserialization and the message from
    /// <c>[Required]</c> would never reach the client.
    /// </para>
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Task title is required.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Title must be 1 to 200 characters long.")]
    public string Title { get; init; } = string.Empty;

    /// <summary>Optional description, at most 1000 characters.</summary>
    [StringLength(1000, ErrorMessage = "Description must be at most 1000 characters long.")]
    public string? Description { get; init; }

    /// <summary>Task priority. The default is <see cref="TodoPriority.Normal"/>.</summary>
    [EnumDataType(typeof(TodoPriority), ErrorMessage = "Invalid priority value.")]
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;

    /// <summary>Optional identifier of the user (name, ID, or e-mail), at most 200 characters.</summary>
    [StringLength(200, ErrorMessage = "User identifier must be at most 200 characters long.")]
    public string? UserId { get; init; }

    /// <summary>
    /// Optional task due date and time. A supplied timestamp must include an explicit UTC offset
    /// (for example <c>Z</c> or <c>+02:00</c>) and is normalized to UTC by the API.
    /// </summary>
    [JsonConverter(typeof(ExplicitOffsetDateTimeOffsetJsonConverter))]
    public DateTimeOffset? DueAtUtc { get; init; }
}
