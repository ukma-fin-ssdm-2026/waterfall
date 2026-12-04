// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Waterfall.Api.Models.Common;
using Waterfall.Services.Exceptions;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.SavedVacancies;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Api.Controllers;

/// <summary>
/// Керування збереженими вакансіями (лайками / закладками) шукача роботи.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/saved-vacancies")]
[Produces("application/json")]
[SwaggerTag("Керування вподобаними («лайкнутими») вакансіями для рекомендацій та статистики")]
public class SavedVacanciesController : ApiControllerBase
{
    private readonly ISavedVacancyService _savedVacancyService;
    private readonly IVacancyService _vacancyService;
    private readonly ILogger<SavedVacanciesController> _logger;

    public SavedVacanciesController(
        ISavedVacancyService savedVacancyService,
        IVacancyService vacancyService,
        ILogger<SavedVacanciesController> logger)
    {
        _savedVacancyService = savedVacancyService;
        _vacancyService = vacancyService;
        _logger = logger;
    }

    /// <summary>
    /// Отримати перелік усіх збережених вакансій користувача.
    /// </summary>
    /// <param name="onlyActive">Фільтр: повертати лише активні збережені вакансії (за замовчуванням true).</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="200">Перелік збережених вакансій успішно отримано.</response>
    [HttpGet]
    [SwaggerOperation(
        Summary = "Отримати список збережених вакансій",
        Description = "Повертає перелік вакансій, які користувач зберіг («лайкнув») для подальшого відгуку чи рекомендацій ШІ.",
        OperationId = "GetSavedVacancies",
        Tags = ["SavedVacancies"])]
    [ProducesResponseType(typeof(List<SavedVacancyDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<SavedVacancyDto>>> GetAll(
        [FromQuery(Name = "only_active")] bool onlyActive = true,
        CancellationToken ct = default)
    {
        _logger.LogInformation("Запит списку збережених вакансій (onlyActive={OnlyActive})", onlyActive);
        IReadOnlyList<SavedVacancyDto> items = await _savedVacancyService.GetAllAsync(CurrentUserId!.Value, onlyActive, ct);
        return Ok(items);
    }

    /// <summary>
    /// Отримати детальну інформацію про збережену вакансію за її ID.
    /// </summary>
    /// <param name="id">Ідентифікатор запису збереженої вакансії.</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="200">Збережену вакансію успішно знайдено.</response>
    /// <response code="404">Збережену вакансію не знайдено.</response>
    [HttpGet("{id:guid}")]
    [SwaggerOperation(
        Summary = "Отримати збережену вакансію за ID",
        Description = "Повертає інформацію про збережену вакансію включно з нотатками шукача роботи.",
        OperationId = "GetSavedVacancyById",
        Tags = ["SavedVacancies"])]
    [ProducesResponseType(typeof(SavedVacancyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SavedVacancyDto>> GetById([FromRoute] Guid id, CancellationToken ct)
    {
        SavedVacancyDto? item = await _savedVacancyService.GetByIdAsync(id, CurrentUserId!.Value, ct);

        if (item is null)
        {
            return ErrorNotFound($"Збережену вакансію з ID '{id}' не знайдено.");
        }

        return Ok(item);
    }

    /// <summary>
    /// Додати вакансію до списку збережених («лайкнути»).
    /// </summary>
    /// <param name="request">Ідентифікатор вакансії та необов'язкові нотатки користувача.</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="201">Вакансію успішно додано до збережених.</response>
    /// <response code="400">Помилка валідації вхідних даних.</response>
    /// <response code="404">Вакансію з вказаним vacancy_id не знайдено.</response>
    /// <response code="409">Ця вакансія вже додана до списку збережених.</response>
    [HttpPost]
    [SwaggerOperation(
        Summary = "Зберегти вакансію у вподобані",
        Description = "Додає вакансію до списку вподобань.",
        OperationId = "SaveVacancy",
        Tags = ["SavedVacancies"])]
    [ProducesResponseType(typeof(SavedVacancyDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SavedVacancyDto>> Save([FromBody] SaveVacancyRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідний запит збереження вакансії.");
        }

        VacancyDto? vacancy = await _vacancyService.GetByIdAsync(request.VacancyId, ct, CurrentUserId);

        if (vacancy is null)
        {
            return ErrorNotFound($"Неможливо зберегти вакансію: вакансію з ID '{request.VacancyId}' не знайдено.");
        }

        try
        {
            SavedVacancyDto saved = await _savedVacancyService.SaveAsync(request, CurrentUserId!.Value, ct);

            return CreatedAtAction(
                nameof(GetById),
                new { id = saved.Id },
                saved);
        }
        catch (DuplicateSavedVacancyException)
        {
            return ErrorConflict($"Вакансію з ID '{request.VacancyId}' уже було додано до списку збережених раніше.");
        }
    }

    /// <summary>
    /// Замінити нотатку до збереженої вакансії (FR-005). Дата збереження не змінюється.
    /// </summary>
    /// <param name="vacancyId">Ідентифікатор вакансії в закладках (збігається з id запису збереження).</param>
    /// <param name="request">Нова нотатка; порожнє значення очищує нотатку.</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="200">Нотатку оновлено, повертається оновлений запис.</response>
    /// <response code="400">Нотатка довша за 500 символів.</response>
    /// <response code="404">Закладку цього користувача не знайдено.</response>
    [HttpPut("{vacancyId:guid}")]
    [SwaggerOperation(
        Summary = "Редагувати нотатку до збереженої вакансії",
        Description = "Повна заміна нотатки; порожнє значення очищує її. Доступно лише власнику закладки.",
        OperationId = "UpdateSavedVacancyNotes",
        Tags = ["SavedVacancies"])]
    [ProducesResponseType(typeof(SavedVacancyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SavedVacancyDto>> UpdateNotes(
        [FromRoute] Guid vacancyId,
        [FromBody] UpdateSavedNotesRequest request,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідний запит оновлення нотатки.");
        }

        SavedVacancyDto? updated = await _savedVacancyService.UpdateNotesAsync(
            vacancyId, CurrentUserId!.Value, request.Notes, ct);

        if (updated is null)
        {
            return ErrorNotFound($"Збережену вакансію з ID '{vacancyId}' не знайдено.");
        }

        return Ok(updated);
    }

    /// <summary>
    /// Видалити вакансію зі списку збережених.
    /// </summary>
    /// <param name="id">Унікальний ідентифікатор збереженої вакансії.</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="204">Вакансію успішно видалено зі збережених.</response>
    /// <response code="404">Запис у збережених вакансіях не знайдено.</response>
    [HttpDelete("{id:guid}")]
    [SwaggerOperation(
        Summary = "Видалити збережену вакансію",
        Description = "Видаляє вказану вакансію зі списку вподобань користувача.",
        OperationId = "DeleteSavedVacancy",
        Tags = ["SavedVacancies"])]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete([FromRoute] Guid id, CancellationToken ct)
    {
        bool deleted = await _savedVacancyService.DeleteAsync(id, CurrentUserId!.Value, ct);

        if (!deleted)
        {
            return ErrorNotFound($"Збережену вакансію з ID '{id}' не знайдено для видалення.");
        }

        return NoContent();
    }
}
