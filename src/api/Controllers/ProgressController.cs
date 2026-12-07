// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Waterfall.Api.Models.Common;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Profile;

namespace Waterfall.Api.Controllers;

/// <summary>
/// Експорт і відновлення прогресу користувача (FR-013). Власник — лише з JWT (THR-12).
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/profile/progress")]
[Produces("application/json")]
[SwaggerTag("Експорт і відновлення прогресу користувача (FR-013)")]
public class ProgressController : ApiControllerBase
{
    private readonly IUserProgressService _progressService;

    public ProgressController(IUserProgressService progressService)
    {
        _progressService = progressService;
    }

    /// <summary>Експортувати збережені вакансії, історію пошуку й переглядів у JSON.</summary>
    [HttpGet]
    [SwaggerOperation(
        Summary = "Експортувати прогрес користувача",
        Description = "Повертає версійований знімок прогресу: збережені вакансії з нотатками, пошукові запити, перегляди та informational statistics. Адреса профілю не входить до backup.",
        OperationId = "ExportUserProgress",
        Tags = ["Progress"])]
    [ProducesResponseType(typeof(UserProgressBackupDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProgressBackupDto>> Export(CancellationToken ct)
    {
        if (CurrentUserId is not { } userId)
        {
            return ErrorUnauthorized("Користувач не авторизований.");
        }

        return Ok(await _progressService.ExportAsync(userId, ct));
    }

    /// <summary>Злити знімок прогресу у профіль поточного користувача.</summary>
    [HttpPost]
    [SwaggerOperation(
        Summary = "Імпортувати прогрес користувача",
        Description = "Додає відсутні закладки, пошукові запити й перегляди; повторний імпорт не створює дублікатів. Статистика перераховується на сервері.",
        OperationId = "ImportUserProgress",
        Tags = ["Progress"])]
    [ProducesResponseType(typeof(ImportProgressResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ImportProgressResultDto>> Import(
        [FromBody] UserProgressBackupDto backup,
        CancellationToken ct)
    {
        if (CurrentUserId is not { } userId)
        {
            return ErrorUnauthorized("Користувач не авторизований.");
        }

        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідний файл резервної копії.");
        }

        try
        {
            return Ok(await _progressService.ImportAsync(userId, backup, ct));
        }
        catch (ArgumentException ex)
        {
            return ErrorBadRequest(ex.Message);
        }
    }
}
