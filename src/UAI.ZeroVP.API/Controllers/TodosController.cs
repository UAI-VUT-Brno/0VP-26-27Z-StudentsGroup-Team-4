using System.Globalization;
using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.API.ModelBinding;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.Querying;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.API.Controllers;

/// <summary>
/// REST API for managing the to-do list.
/// The controller depends only on <see cref="ITodoRepository"/> and is unaware
/// of the underlying storage implementation.
/// </summary>
[ApiController]
[Route("api/todos")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, MediaTypeNames.Application.ProblemJson)]
public sealed class TodosController : ControllerBase
{
    private readonly ITodoRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TodosController> _logger;

    /// <summary>Creates the controller with dependencies from the DI container.</summary>
    public TodosController(ITodoRepository repository, TimeProvider timeProvider, ILogger<TodosController> logger)
    {
        _repository = repository;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Returns the list of tasks, optionally filtered by completion state and user.</summary>
    /// <param name="isCompleted">Completion filter (<c>true</c>/<c>false</c>); omit for no filter.</param>
    /// <param name="userId">
    /// Owner filter (case-insensitive); omit for tasks of every owner, send it empty (<c>?userId=</c>)
    /// for tasks without an owner.
    /// </param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="200">Tasks ordered by priority and creation time.</response>
    /// <response code="400">The <c>isCompleted</c> parameter is neither <c>true</c> nor <c>false</c>, or <c>userId</c> was sent more than once.</response>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> GetAll(
        [FromQuery] bool? isCompleted,
        [ModelBinder(BinderType = typeof(UserIdQueryModelBinder))] string? userId,
        CancellationToken cancellationToken)
    {
        var items = await _repository.GetAllAsync(TodoQueryMapper.Create(isCompleted, userId), cancellationToken);

        return Ok(items.Select(item => item.ToDto()).ToList());
    }

    /// <summary>Returns incomplete tasks whose due date is before the specified time.</summary>
    /// <param name="asOfUtc">Reference timestamp as ISO 8601 date and time with a required offset (e.g. '2026-11-18T10:00:00Z'); defaults to current UTC time when omitted.</param>
    /// <param name="userId">Owner filter with the same meaning as in <see cref="GetAll"/>.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="200">Incomplete overdue tasks ordered by due date and priority.</response>
    /// <response code="400">The <c>asOfUtc</c> parameter is missing an offset or is not a valid date and time, or <c>userId</c> was sent more than once.</response>
    [HttpGet("overdue")]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> GetOverdue(
        [ModelBinder(BinderType = typeof(AsOfUtcModelBinder))] DateTimeOffset? asOfUtc,
        [ModelBinder(BinderType = typeof(UserIdQueryModelBinder))] string? userId,
        CancellationToken cancellationToken)
    {
        // The binder already converts the value to UTC.
        var referenceTime = asOfUtc ?? _timeProvider.GetUtcNow();
        var items = await _repository.GetOverdueAsync(new OverdueTodoQuery(referenceTime, userId), cancellationToken);

        return Ok(items.Select(item => item.ToDto()).ToList());
    }

    /// <summary>Returns a single task by its identifier.</summary>
    /// <param name="id">Task identifier.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="200">The matching task.</response>
    /// <response code="404">No task with the given identifier exists.</response>
    [HttpGet("{id:guid}", Name = nameof(GetById))]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<TodoItemDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var item = await _repository.GetByIdAsync(id, cancellationToken);

        return item is null ? NotFoundTodo(id) : Ok(item.ToDto());
    }

    /// <summary>Creates a new task, optionally with a due date (<c>dueAtUtc</c>).</summary>
    /// <param name="request">Fields of the new task.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="201">The task was created; the <c>Location</c> header points to the new resource.</response>
    /// <response code="400">The input data failed validation (including a missing body).</response>
    /// <response code="409">
    /// The randomly generated identifier is already taken. Practically impossible; kept so that the
    /// repository's duplicate check always maps to a defined response.
    /// </response>
    [HttpPost]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<TodoItemDto>> Create(
        [FromBody] CreateTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entity = request.ToEntity(_timeProvider.GetUtcNow());
        TodoItem created;
        try
        {
            created = await _repository.AddAsync(entity, cancellationToken);
        }
        catch (TodoAlreadyExistsException exception)
        {
            return ConflictDuplicateTodo(exception.TodoId);
        }

        _logger.LogInformation(LogEvents.TodoCreated, "Created task {TodoId} ({Title}).", created.Id, LogSanitizer.ForLog(created.Title));

        return CreatedAtRoute(nameof(GetById), new { id = created.Id }, created.ToDto());
    }

    /// <summary>
    /// Creates a weekly sequence of the same task: the first occurrence on <c>firstDueAtUtc</c>
    /// plus <c>repeatCount</c> more, each exactly seven days after the previous one.
    /// </summary>
    /// <remarks>
    /// The occurrences are ordinary, independent tasks - no recurrence rule is stored.
    /// Updating, completing or deleting one occurrence does not change the others.
    /// All occurrences are created together or not at all (in the shared mode with a single write of the
    /// file) and are stored like any other task.
    /// </remarks>
    /// <param name="request">Task fields, first due date and number of further occurrences.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="201">
    /// The created occurrences in chronological order (<c>repeatCount</c> + 1 tasks).
    /// There is no <c>Location</c> header because the result is a set of tasks, not one resource.
    /// </response>
    /// <response code="400">
    /// The task fields, the first due date or the repeat count (1-52) did not pass validation.
    /// No task is created.
    /// </response>
    /// <response code="409">A randomly generated identifier in the batch is already taken (practically impossible).</response>
    [HttpPost("repeat")]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> CreateWeekly(
        [FromBody] CreateWeeklyTodoItemsRequest request,
        CancellationToken cancellationToken)
    {
        var entities = request.ToEntities(_timeProvider.GetUtcNow());
        IReadOnlyList<TodoItem> created;
        try
        {
            created = await _repository.AddRangeAsync(entities, cancellationToken);
        }
        catch (TodoAlreadyExistsException exception)
        {
            return ConflictDuplicateTodo(exception.TodoId);
        }

        // The request always produces at least two occurrences (repeatCount >= 1).
        _logger.LogInformation(
            LogEvents.WeeklyTodosCreated,
            "Created {Count} weekly occurrences of task '{Title}' (first due {FirstDueAtUtc}, last due {LastDueAtUtc}).",
            created.Count,
            LogSanitizer.ForLog(created[0].Title),
            FormatUtc(created[0].DueAtUtc),
            FormatUtc(created[^1].DueAtUtc));

        // StatusCode instead of CreatedAtRoute: there is no single resource to point a Location header at.
        return StatusCode(StatusCodes.Status201Created, created.Select(item => item.ToDto()).ToList());
    }

    /// <summary>
    /// Overwrites an existing task with new values.
    /// Uses optimistic concurrency (<c>skills/issue-to-pr/rules/architecture.md</c>, section 4.1): <paramref name="request"/>
    /// carries the version last read by the client (<see cref="UpdateTodoItemRequest.Version"/>).
    /// If someone else modified the task in the meantime, returns <c>409 Conflict</c> and leaves
    /// data unchanged instead of silently overwriting ("last write wins", issue 0VP-T4-F13).
    /// </summary>
    /// <param name="id">Task identifier.</param>
    /// <param name="request">Complete new state of the task and the version last read by the client.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="200">Updated task; <c>version</c> in the response is one higher than in the request.</response>
    /// <response code="400">Input data failed validation (including missing or invalid <c>version</c>).</response>
    /// <response code="404">No task with the given identifier exists.</response>
    /// <response code="409">
    /// The stored version differs from the request version (another caller updated the task), or the
    /// version reached its maximum value and the task can no longer be changed.
    /// </response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<TodoItemDto>> Update(
        Guid id,
        [FromBody] UpdateTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFoundTodo(id);
        }

        // [ApiController] has already rejected a request without a version ([Required] on Version).
        var expectedVersion = request.Version!.Value;
        request.ApplyTo(entity, _timeProvider.GetUtcNow());

        var outcome = await _repository.UpdateAsync(entity, expectedVersion, cancellationToken);

        return ToActionResult(outcome, id, expectedVersion, LogEvents.TodoUpdated, "updating");
    }

    /// <summary>
    /// Marks an open task as completed. If the task is already completed, returns its current state
    /// without changing its version or timestamps. For an open task, reads the current task version
    /// first and passes it as the expected version to
    /// <see cref="ITodoRepository.UpdateAsync(UAI.ZeroVP.Data.Entities.TodoItem, int, CancellationToken)"/>
    /// (optimistic concurrency, <c>skills/issue-to-pr/rules/architecture.md</c>, section 4.1). A concurrent change to that task
    /// between the read and write (including a concurrent <c>PUT</c>) therefore results in
    /// <c>409 Conflict</c> rather than a silent overwrite (issue 0VP-T4-F13).
    /// </summary>
    /// <param name="id">Task identifier.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="200">The task, completed if it was open; an already-completed task is returned unchanged.</response>
    /// <response code="404">No task with the given identifier exists.</response>
    /// <response code="409">
    /// Another caller modified the open task in the meantime, or its version reached the maximum value.
    /// </response>
    [HttpPost("{id:guid}/complete")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, MediaTypeNames.Application.ProblemJson)]
    public async Task<ActionResult<TodoItemDto>> Complete(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFoundTodo(id);
        }

        if (entity.IsCompleted)
        {
            return Ok(entity.ToDto());
        }

        var expectedVersion = entity.Version;
        entity.SetCompletionState(isCompleted: true, _timeProvider.GetUtcNow());

        var outcome = await _repository.UpdateAsync(entity, expectedVersion, cancellationToken);

        return ToActionResult(outcome, id, expectedVersion, LogEvents.TodoCompleted, "completing");
    }

    /// <summary>Deletes a task.</summary>
    /// <param name="id">Task identifier.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <response code="204">The task was deleted.</response>
    /// <response code="404">No task with the given identifier exists.</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, MediaTypeNames.Application.ProblemJson)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!await _repository.DeleteAsync(id, cancellationToken))
        {
            return NotFoundTodo(id);
        }

        _logger.LogInformation(LogEvents.TodoDeleted, "Deleted task {TodoId}.", id);

        return NoContent();
    }

    /// <summary>Formats a UTC instant for the log in a culture-independent ISO 8601 form.</summary>
    private static string? FormatUtc(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Maps the result of an update to the response: 200 with the stored task (logged with
    /// <paramref name="successEvent"/>), 409 for a version conflict or an exhausted version, 404 when the task was deleted meanwhile.
    /// </summary>
    private ObjectResult ToActionResult(TodoUpdateOutcome outcome, Guid id, int expectedVersion, EventId successEvent, string operation)
    {
        switch (outcome.Result)
        {
            case TodoUpdateResult.Updated:
                var stored = outcome.Item!;
                _logger.LogInformation(
                    successEvent,
                    "Finished {Operation} task {TodoId} (version {Version}).",
                    operation,
                    id,
                    stored.Version);
                return Ok(stored.ToDto());

            case TodoUpdateResult.VersionConflict:
                _logger.LogWarning(
                    LogEvents.TodoUpdateConflict,
                    "Version conflict when {Operation} task {TodoId} (expected version {ExpectedVersion}).",
                    operation,
                    id,
                    expectedVersion);
                return ConflictTodo(id);

            case TodoUpdateResult.VersionExhausted:
                _logger.LogWarning(
                    LogEvents.TodoUpdateConflict,
                    "Version limit reached when {Operation} task {TodoId} (expected version {ExpectedVersion}).",
                    operation,
                    id,
                    expectedVersion);
                return VersionExhaustedTodo(id);

            case TodoUpdateResult.NotFound:
                return NotFoundTodo(id);

            default:
                throw new InvalidOperationException($"Unexpected update result {outcome.Result}.");
        }
    }

    /// <summary>Uniform 404 ProblemDetails response.</summary>
    private ObjectResult NotFoundTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Task not found",
        detail: $"Task '{id}' does not exist.");

    /// <summary>Uniform 409 ProblemDetails response for version conflicts (<c>skills/issue-to-pr/rules/architecture.md</c>, section 5.4).</summary>
    private ObjectResult ConflictTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Concurrent modification",
        detail: $"Task '{id}' was changed by someone else. Reload it and retry with the current version.");

    /// <summary>Uniform 409 ProblemDetails response when a task version cannot be incremented.</summary>
    private ObjectResult VersionExhaustedTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Version limit reached",
        detail: $"Task '{id}' cannot be updated because its version reached the maximum value.");

    /// <summary>Uniform 409 ProblemDetails response when a task identifier already exists.</summary>
    private ObjectResult ConflictDuplicateTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Task already exists",
        detail: $"Task '{id}' already exists.");
}
