using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using UAI.ZeroVP.API.Logging;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.API.Controllers;

/// <summary>
/// REST rozhraní nad seznamem úkolů.
/// Kontroler zná pouze rozhraní <see cref="ITodoRepository"/> – nikoli to,
/// že za ním stojí paměťové úložiště.
/// </summary>
[ApiController]
[Route("api/todos")]
[Produces("application/json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public sealed class TodosController : ControllerBase
{
    private readonly ITodoRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TodosController> _logger;

    /// <summary>Vytvoří kontroler se závislostmi z DI kontejneru.</summary>
    public TodosController(ITodoRepository repository, TimeProvider timeProvider, ILogger<TodosController> logger)
    {
        _repository = repository;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Vrátí seznam úkolů, volitelně filtrovaný podle stavu dokončení a uživatele.</summary>
    /// <param name="isCompleted">Filtr <c>true</c>/<c>false</c>; vynechání znamená bez filtru.</param>
    /// <param name="userId">Identifikátor uživatele; vynechání znamená bez filtru.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Seznam úkolů seřazený podle priority a data vzniku.</response>
    /// <response code="400">Hodnota parametru <c>isCompleted</c> není <c>true</c> ani <c>false</c>.</response>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> GetAll(
        [FromQuery] bool? isCompleted,
        [FromQuery] string? userId,
        CancellationToken cancellationToken)
    {
        var userIdFilter = NormalizeUserIdFilter(userId, Request);

        var items = await _repository.GetAllAsync(isCompleted, userIdFilter, cancellationToken);

        return Ok(items.Select(item => item.ToDto()).ToList());
    }

    /// <summary>
    /// Regulární výraz vyžadující ISO 8601 datum a čas s explicitním offsetem ('Z' nebo '±HH:MM').
    /// Používá <c>\z</c> místo <c>$</c>, protože <c>$</c> by v .NET povolilo i koncový znak nového řádku.
    /// </summary>
    private static readonly Regex AsOfUtcPattern = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?(Z|[+-]\d{2}:\d{2})\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Vrátí nedokončené úkoly s termínem před zadaným časem.</summary>
    /// <param name="asOfUtc">Referenční čas jako ISO 8601 datum a čas s povinným offsetem (např. '2026-11-18T10:00:00Z'); při vynechání se použije aktuální UTC čas.</param>
    /// <param name="userId">Identifikátor uživatele; vynechání znamená bez filtru.</param>
    /// <param name="cancellationToken">Token pro zrušení operace.</param>
    /// <response code="200">Nedokončené úkoly po termínu, seřazené podle termínu a priority.</response>
    /// <response code="400">Hodnota parametru <c>asOfUtc</c> chybí offset nebo není platné datum a čas.</response>
    [HttpGet("overdue")]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> GetOverdue(
        [FromQuery] string? asOfUtc,
        [FromQuery] string? userId,
        CancellationToken cancellationToken)
    {
        var userIdFilter = NormalizeUserIdFilter(userId, Request);

        var asOfUtcProvided = Request?.Query.ContainsKey("asOfUtc") == true;

        DateTimeOffset referenceTime;
        if (!asOfUtcProvided)
        {
            referenceTime = _timeProvider.GetUtcNow();
        }
        else if (string.IsNullOrEmpty(asOfUtc) || !TryParseAsOfUtc(asOfUtc, out referenceTime))
        {
            ModelState.AddModelError(
                nameof(asOfUtc),
                "Hodnota 'asOfUtc' musí být platné ISO 8601 datum a čas s explicitním offsetem ('Z' nebo '±HH:MM'), např. '2026-11-18T10:00:00Z'.");

            return ValidationProblem(ModelState);
        }

        var items = await _repository.GetOverdueAsync(referenceTime, userIdFilter, cancellationToken);

        return Ok(items.Select(item => item.ToDto()).ToList());
    }

    /// <summary>
    /// Ověří, že <paramref name="value"/> je ISO 8601 datum a čas s explicitním offsetem,
    /// a nespoléhá se na výchozí chování <see cref="DateTimeOffset"/>, které by u hodnoty
    /// bez offsetu tiše dosadilo časovou zónu serveru.
    /// </summary>
    private static bool TryParseAsOfUtc(string value, out DateTimeOffset result)
    {
        if (!AsOfUtcPattern.IsMatch(value))
        {
            result = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out result);
    }

    /// <summary>Vrátí jeden úkol podle identifikátoru.</summary>
    /// <response code="200">Nalezený úkol.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje.</response>
    [HttpGet("{id:guid}", Name = nameof(GetById))]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TodoItemDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var item = await _repository.GetByIdAsync(id, cancellationToken);

        return item is null ? NotFoundTodo(id) : Ok(item.ToDto());
    }

    /// <summary>Založí nový úkol.</summary>
    /// <response code="201">Úkol byl vytvořen; hlavička <c>Location</c> odkazuje na nový zdroj.</response>
    /// <response code="400">Vstupní data neprošla validací.</response>
    [HttpPost]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TodoItemDto>> Create(
        [FromBody] CreateTodoItemRequest request,
        CancellationToken cancellationToken)
    {
        var entity = request.ToEntity(_timeProvider.GetUtcNow());
        var created = await _repository.AddAsync(entity, cancellationToken);

        _logger.LogInformation(LogEvents.TodoCreated, "Vytvořen úkol {TodoId} ({Title}).", created.Id, LogSanitizer.ForLog(created.Title));

        return CreatedAtRoute(nameof(GetById), new { id = created.Id }, created.ToDto());
    }

    /// <summary>
    /// Creates a weekly sequence of the same task: the first occurrence on <c>firstDueAtUtc</c>
    /// plus <c>repeatCount</c> more, each exactly seven days after the previous one.
    /// </summary>
    /// <remarks>
    /// The occurrences are ordinary, independent tasks - no recurrence rule is stored.
    /// Updating, completing or deleting one occurrence does not change the others.
    /// All occurrences are created together or not at all. Like all data, they are kept
    /// in memory only and do not survive an application restart.
    /// </remarks>
    /// <response code="201">
    /// The created occurrences in chronological order (<c>repeatCount</c> + 1 tasks).
    /// There is no <c>Location</c> header because the result is a set of tasks, not one resource.
    /// </response>
    /// <response code="400">
    /// The task fields, the first due date or the repeat count (1-52) did not pass validation.
    /// No task is created.
    /// </response>
    [HttpPost("repeat")]
    [ProducesResponseType(typeof(IReadOnlyList<TodoItemDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<TodoItemDto>>> CreateWeekly(
        [FromBody] CreateWeeklyTodoItemsRequest request,
        CancellationToken cancellationToken)
    {
        var entities = request.ToEntities(_timeProvider.GetUtcNow());
        var created = await _repository.AddRangeAsync(entities, cancellationToken);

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
    /// Přepíše existující úkol novými hodnotami.
    /// Používá optimistickou souběžnost (<c>architecture.md</c> §4.1): <paramref name="request"/>
    /// nese verzi, kterou klient naposledy přečetl (<see cref="UpdateTodoItemRequest.Version"/>).
    /// Pokud úkol mezitím změnil někdo jiný, vrátí se <c>409 Conflict</c> a nic se nezmění -
    /// místo tichého přepsání jeho změny ("last write wins", issue 0VP-T4-F13).
    /// </summary>
    /// <response code="200">Aktualizovaný úkol; <c>version</c> v odpovědi je o jedna vyšší než v požadavku.</response>
    /// <response code="400">Vstupní data neprošla validací (včetně chybějící nebo neplatné <c>version</c>).</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje.</response>
    /// <response code="409">Uložená verze úkolu se liší od verze v požadavku; úkol mezitím změnil někdo jiný.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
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

        var expectedVersion = request.Version!.Value;
        request.ApplyTo(entity, _timeProvider.GetUtcNow());

        var result = await _repository.UpdateAsync(entity, expectedVersion, cancellationToken);

        switch (result)
        {
            case TodoUpdateResult.Updated:
                entity.Version = expectedVersion + 1;
                return Ok(entity.ToDto());

            case TodoUpdateResult.VersionConflict:
                _logger.LogWarning(
                    LogEvents.TodoUpdateConflict,
                    "Konflikt verzí při aktualizaci úkolu {TodoId} (očekávaná verze {ExpectedVersion}).",
                    id,
                    expectedVersion);
                return ConflictTodo(id);

            default:
                return NotFoundTodo(id);
        }
    }

    /// <summary>
    /// Označí úkol za dokončený.
    /// Nejdřív přečte aktuální verzi úkolu a tu pak pošle jako očekávanou do
    /// <see cref="ITodoRepository.UpdateAsync(UAI.ZeroVP.Data.Entities.TodoItem, int, CancellationToken)"/>
    /// (optimistická souběžnost, <c>architecture.md</c> §4.1). Souběžná změna stejného úkolu mezi
    /// přečtením a zápisem (včetně souběžného <c>PUT</c>) tak skončí jako <c>409 Conflict</c>,
    /// a ne jako tiché přepsání (issue 0VP-T4-F13).
    /// </summary>
    /// <response code="200">Úkol po změně stavu; <c>version</c> v odpovědi je o jedna vyšší než před voláním.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje.</response>
    /// <response code="409">Úkol mezitím změnil někdo jiný.</response>
    [HttpPost("{id:guid}/complete")]
    [ProducesResponseType(typeof(TodoItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TodoItemDto>> Complete(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFoundTodo(id);
        }

        var expectedVersion = entity.Version;
        entity.SetCompletionState(isCompleted: true, _timeProvider.GetUtcNow());

        var result = await _repository.UpdateAsync(entity, expectedVersion, cancellationToken);

        switch (result)
        {
            case TodoUpdateResult.Updated:
                entity.Version = expectedVersion + 1;
                return Ok(entity.ToDto());

            case TodoUpdateResult.VersionConflict:
                _logger.LogWarning(
                    LogEvents.TodoUpdateConflict,
                    "Konflikt verzí při dokončování úkolu {TodoId} (očekávaná verze {ExpectedVersion}).",
                    id,
                    expectedVersion);
                return ConflictTodo(id);

            default:
                return NotFoundTodo(id);
        }
    }

    /// <summary>Smaže úkol.</summary>
    /// <response code="204">Úkol byl smazán.</response>
    /// <response code="404">Úkol se zadaným identifikátorem neexistuje.</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!await _repository.DeleteAsync(id, cancellationToken))
        {
            return NotFoundTodo(id);
        }

        _logger.LogInformation(LogEvents.TodoDeleted, "Smazán úkol {TodoId}.", id);

        return NoContent();
    }

    /// <summary>
    /// Normalizes the <c>?userId=</c> query filter for <see cref="GetAll"/> and <see cref="GetOverdue"/>.
    /// <list type="bullet">
    /// <item><description>Omitted entirely (no <c>userId</c> key in the query string) -&gt; <c>null</c>: no filter, tasks of every user.</description></item>
    /// <item><description>
    /// Present (<c>?userId=</c>, <c>?userId=%20</c>, ...) -&gt; the value, trimmed. ASP.NET Core binds an
    /// empty <c>?userId=</c> to <c>null</c>, which would otherwise silently mean "no filter" and return
    /// the tasks of every user, so an explicitly present but empty/whitespace-only value is turned into
    /// <see cref="string.Empty"/> instead, which matches nothing (stored user IDs are never empty).
    /// </description></item>
    /// <item><description>A non-empty value is trimmed, so <c>?userId=%20anna%20</c> matches <c>anna</c>.</description></item>
    /// </list>
    /// </summary>
    private static string? NormalizeUserIdFilter(string? userId, HttpRequest? request)
    {
        if (userId is null)
        {
            return request?.Query.ContainsKey("userId") == true ? string.Empty : null;
        }

        return userId.Trim();
    }

    /// <summary>Formats a UTC instant for the log in a culture-independent ISO 8601 form.</summary>
    private static string? FormatUtc(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Jednotná odpověď 404 ve formátu ProblemDetails.</summary>
    private ObjectResult NotFoundTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Úkol nenalezen",
        detail: $"Úkol s identifikátorem {id} neexistuje.");

    /// <summary>Jednotná odpověď 409 ve formátu ProblemDetails při konfliktu verzí (architecture.md §5.4).</summary>
    private ObjectResult ConflictTodo(Guid id) => Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Concurrent modification",
        detail: $"Task '{id}' was changed by someone else. Reload it and retry with the current version.");
}
