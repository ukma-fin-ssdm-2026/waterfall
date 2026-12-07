// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.AspNetCore.Mvc;
using Waterfall.Api.Controllers;
using Waterfall.Api.Models.Common;
using Waterfall.Services.Models.Profile;

namespace Waterfall.Api.Tests;

/// <summary>Тести ендпоінтів експорту/імпорту прогресу (FR-013).</summary>
public sealed class ProgressControllerTests
{
    private readonly FakeUserProgressService _service = new();
    private readonly ProgressController _controller;
    private readonly Guid _userId = Guid.NewGuid();

    public ProgressControllerTests()
    {
        _controller = new ProgressController(_service);
        ControllerTestContext.Setup(_controller, currentUserId: _userId);
    }

    [Fact]
    public async Task Export_ReturnsOkWithBackupForCurrentUser()
    {
        _service.BackupToReturn = new UserProgressBackupDto { ExportedAt = DateTimeOffset.UtcNow };

        ActionResult<UserProgressBackupDto> result = await _controller.Export(CancellationToken.None);

        UserProgressBackupDto backup = Assert.IsType<UserProgressBackupDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(_service.BackupToReturn.ExportedAt, backup.ExportedAt);
        Assert.Contains(_service.Calls, c => c.Action == "export" && c.UserId == _userId);
    }

    [Fact]
    public async Task Export_WithoutUserId_Returns401()
    {
        ControllerTestContext.Setup(_controller);

        ActionResult<UserProgressBackupDto> result = await _controller.Export(CancellationToken.None);

        UnauthorizedObjectResult unauthorized = Assert.IsType<UnauthorizedObjectResult>(result.Result);
        Assert.Equal("UNAUTHORIZED", Assert.IsType<ApiErrorResponse>(unauthorized.Value).Error.Code);
        Assert.Empty(_service.Calls);
    }

    [Fact]
    public async Task Import_PassesBackupToServiceAndReturnsCounts()
    {
        UserProgressBackupDto backup = new()
        {
            SavedVacancies = [new SavedVacancyBackupDto { VacancyId = Guid.NewGuid() }]
        };

        ActionResult<ImportProgressResultDto> result = await _controller.Import(backup, CancellationToken.None);

        ImportProgressResultDto dto = Assert.IsType<ImportProgressResultDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(1, dto.TotalImported);
        Assert.Same(backup, _service.ImportedBackup);
        Assert.Contains(_service.Calls, c => c.Action == "import" && c.UserId == _userId);
    }

    [Fact]
    public async Task Import_WhenBackupInvalid_Returns400()
    {
        _service.Error = new ArgumentException("Непідтримувана версія файлу");

        ActionResult<ImportProgressResultDto> result = await _controller.Import(
            new UserProgressBackupDto { Version = 99 }, CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("VALIDATION_ERROR", Assert.IsType<ApiErrorResponse>(badRequest.Value).Error.Code);
    }

    [Fact]
    public async Task Import_WithoutUserId_Returns401()
    {
        ControllerTestContext.Setup(_controller);

        ActionResult<ImportProgressResultDto> result = await _controller.Import(new UserProgressBackupDto(), CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
        Assert.Empty(_service.Calls);
    }
}
