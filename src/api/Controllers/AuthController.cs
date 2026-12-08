// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Swashbuckle.AspNetCore.Annotations;
using Waterfall.Api.Extensions;
using Waterfall.Api.Models.Common;
using Waterfall.Services.Exceptions;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Models.Auth;

namespace Waterfall.Api.Controllers;

/// <summary>
/// Реєстрація та вхід користувачів (випуск access-JWT).
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
[AllowAnonymous]
[SwaggerTag("Реєстрація та вхід користувачів платформи Waterfall (JWT)")]
public class AuthController : ApiControllerBase
{
    private readonly IAuthenticationService _authService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(IAuthenticationService authService, ILogger<AuthController> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    /// <summary>
    /// Зареєструвати нового користувача та видати access-JWT.
    /// </summary>
    /// <param name="request">Email, пароль (12–32 символи + цифра) та роль (0 = JobSeeker, 1 = Analyst).</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="201">Користувача зареєстровано, токен видано.</response>
    /// <response code="400">Помилка валідації вхідного запиту.</response>
    /// <response code="409">Email вже зареєстровано.</response>
    [HttpPost("register")]
    [SwaggerOperation(
        Summary = "Зареєструвати користувача",
        Description = "Створює обліковий запис (роль: 0 = JobSeeker, 1 = Analyst) та повертає access-JWT на 15 хвилин.",
        OperationId = "Register",
        Tags = ["Auth"])]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідні дані запиту реєстрації.");
        }

        _logger.LogInformation("Запит реєстрації отримано.");

        try
        {
            AuthResponse response = await _authService.RegisterAsync(request, ct);
            return StatusCode(StatusCodes.Status201Created, response);
        }
        catch (DuplicateEmailException)
        {
            return ErrorConflict("Користувач із таким email вже існує.");
        }
    }

    /// <summary>
    /// Увійти та отримати access-JWT.
    /// </summary>
    /// <param name="request">Email та пароль.</param>
    /// <param name="ct">Токен скасування операції.</param>
    /// <response code="200">Вхід успішний, токен видано.</response>
    /// <response code="400">Помилка валідації вхідного запиту.</response>
    /// <response code="401">Невірні облікові дані (однакове повідомлення для обох причин, THR-01).</response>
    /// <response code="429">Забагато спроб входу з цієї адреси (5 за хвилину) або обліковий запис тимчасово заблоковано (THR-01); заголовок Retry-After каже, скільки чекати.</response>
    [HttpPost("login")]
    [EnableRateLimiting(AuthRateLimitingExtensions.PolicyName)]
    [SwaggerOperation(
        Summary = "Увійти",
        Description = "Перевіряє облікові дані та повертає access-JWT на 15 хвилин.",
        OperationId = "Login",
        Tags = ["Auth"])]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідні дані запиту входу.");
        }

        _logger.LogInformation("Запит входу отримано.");

        try
        {
            AuthResponse response = await _authService.LoginAsync(request, ct);
            return Ok(response);
        }
        catch (InvalidCredentialsException)
        {
            return ErrorUnauthorized("Невірний email або пароль.");
        }
        catch (AccountLockedException ex)
        {
            Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(ex.RetryAfter.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);
            ApiErrorResponse error = ApiErrorResponse.Create(
                code: "ACCOUNT_LOCKED",
                message: "Забагато невдалих спроб входу. Спробуйте пізніше.",
                requestId: RequestId);
            return StatusCode(StatusCodes.Status429TooManyRequests, error);
        }
    }

    /// <summary>
    /// Оновити access-JWT за refresh-токеном (THR-02).
    /// </summary>
    [HttpPost("refresh")]
    [EnableRateLimiting(AuthRateLimitingExtensions.PolicyName)]
    [SwaggerOperation(
        Summary = "Оновити токен",
        Description = "Обертає refresh-токен і видає новий access-JWT на 15 хвилин. Повторне використання старого токена відкликає всі сесії користувача.",
        OperationId = "RefreshToken",
        Tags = ["Auth"])]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідні дані запиту оновлення токена.");
        }

        try
        {
            return Ok(await _authService.RefreshAsync(request, ct));
        }
        catch (InvalidCredentialsException)
        {
            return ErrorUnauthorized("Недійсний refresh-токен.");
        }
    }

    /// <summary>
    /// Вийти: відкликати серверну сесію refresh-токена (THR-02).
    /// </summary>
    [HttpPost("logout")]
    [Authorize]
    [SwaggerOperation(
        Summary = "Вийти",
        Description = "Відкликає поточну сесію; подальше оновлення токена з цим refresh-токеном неможливе.",
        OperationId = "Logout",
        Tags = ["Auth"])]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout([FromBody] RefreshRequest request, CancellationToken ct)
    {
        if (CurrentUserId is not Guid userId)
        {
            return ErrorUnauthorized("Потрібно увійти в обліковий запис.");
        }

        if (!ModelState.IsValid)
        {
            return ErrorBadRequest("Невалідні дані запиту виходу.");
        }

        await _authService.RevokeAsync(userId, request.RefreshToken, ct);
        return NoContent();
    }
}
