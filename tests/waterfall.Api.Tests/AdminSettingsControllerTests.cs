using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Waterfall.Api.Controllers;
using Waterfall.Api.Models.Admin;
using Waterfall.Api.Services;
using Waterfall.Repository.Data;
using Waterfall.Repository.Entities;
using Waterfall.Services.Models.Auth;

namespace Waterfall.Api.Tests;

/// <summary>
/// Роль Admin: бачить і змінює лише системні налаштування сервера (фоновий збір та інтервал).
/// Сховище перевіряється на SQLite у пам'яті й справжній конфігурації з перечитуванням.
/// </summary>
public sealed class AdminSettingsControllerTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _services;
    private readonly IConfigurationRoot _configuration;
    private readonly EfSystemSettingsStore _store;

    public AdminSettingsControllerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        ServiceCollection services = new();
        services.AddDbContext<WaterfallDbContext>(o => o.UseSqlite(_connection));
        _services = services.BuildServiceProvider();

        using (IServiceScope scope = _services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<WaterfallDbContext>().Database.EnsureCreated();
        }

        // Як у Program.cs: базові значення, а in-memory колекція — остання, щоб EfSystemSettingsStore переважав
        _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ingestion:Enabled"] = "false",
                ["Ingestion:Interval"] = "00:30:00",
                ["Ingestion:DjinniPages"] = "1",
                ["Ingestion:RequestDelay"] = "00:00:02"
            })
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        _store = new EfSystemSettingsStore(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _configuration);
    }

    [Fact]
    public async Task Get_Admin_ReturnsCurrentServerSettings()
    {
        await _store.InitializeAsync();
        AdminSettingsController controller = Controller(UserRole.Admin);

        ActionResult<SystemSettingsDto> result = controller.Get();

        SystemSettingsDto settings = Assert.IsType<SystemSettingsDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.False(settings.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromMinutes(30), settings.Interval);
        Assert.Equal(1, settings.DjinniPages);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.RequestDelay);
    }

    [Theory]
    [InlineData(UserRole.JobSeeker)]
    [InlineData(UserRole.Analyst)]
    public async Task NonAdmin_GetsForbidden_AndNothingIsWritten(UserRole role)
    {
        AdminSettingsController controller = Controller(role);

        ObjectResult get = Assert.IsType<ObjectResult>(controller.Get().Result);
        ObjectResult put = Assert.IsType<ObjectResult>((await controller.Update(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromHours(1)
        })).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, get.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, put.StatusCode);

        using IServiceScope scope = _services.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        Assert.Empty(db.SystemSettings);
    }

    [Fact]
    public async Task Update_Admin_PersistsToDatabase_AndServerSeesNewValuesAtOnce()
    {
        await _store.InitializeAsync();
        Guid adminId = Guid.NewGuid();
        AdminSettingsController controller = Controller(UserRole.Admin, adminId);

        ActionResult<SystemSettingsDto> result = await controller.Update(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromDays(1),
            DjinniPages = 4,
            WorkUaPages = 5,
            RobotaUaPages = 2,
            DouPages = 3,
            RequestDelay = TimeSpan.FromSeconds(3)
        });

        SystemSettingsDto updated = Assert.IsType<SystemSettingsDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.True(updated.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromDays(1), updated.Interval);
        Assert.Equal(4, updated.DjinniPages);
        Assert.Equal(5, updated.WorkUaPages);
        Assert.Equal(2, updated.RobotaUaPages);
        Assert.Equal(3, updated.DouPages);
        Assert.Equal(TimeSpan.FromSeconds(3), updated.RequestDelay);
        // Фоновий збір читає саме цей ключ конфігурації
        Assert.True(_configuration.GetValue<bool>("Ingestion:Enabled"));
        Assert.Equal(TimeSpan.FromDays(1), _configuration.GetValue<TimeSpan>("Ingestion:Interval"));
        Assert.Equal(4, _configuration.GetValue<int>("Ingestion:DjinniPages"));
        Assert.Equal(TimeSpan.FromSeconds(3), _configuration.GetValue<TimeSpan>("Ingestion:RequestDelay"));

        using IServiceScope scope = _services.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        SystemSettingDB row = Assert.Single(db.SystemSettings);
        Assert.True(row.BackgroundParsingEnabled);
        Assert.Equal(TimeSpan.FromDays(1), row.Interval);
        Assert.Equal(4, row.DjinniPages);
        Assert.Equal(TimeSpan.FromSeconds(3), row.RequestDelay);
        Assert.Equal(adminId.ToString(), row.ModifiedBy);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public async Task Update_PagesOutOfRange_Returns400(int pages)
    {
        ActionResult<SystemSettingsDto> result = await Controller(UserRole.Admin).Update(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = false,
            Interval = TimeSpan.FromHours(1),
            DjinniPages = pages,
            WorkUaPages = 1,
            RobotaUaPages = 1,
            DouPages = 1,
            RequestDelay = TimeSpan.FromSeconds(2)
        });

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Update_RequestDelayTooShort_Returns400()
    {
        ActionResult<SystemSettingsDto> result = await Controller(UserRole.Admin).Update(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = false,
            Interval = TimeSpan.FromHours(1),
            DjinniPages = 1,
            WorkUaPages = 1,
            RobotaUaPages = 1,
            DouPages = 1,
            RequestDelay = TimeSpan.FromMilliseconds(400)
        });

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(60 * 24 * 2)]
    public async Task Update_IntervalOutOfRange_Returns400(int minutes)
    {
        ActionResult<SystemSettingsDto> result = await Controller(UserRole.Admin).Update(new UpdateSystemSettingsRequest
        {
            BackgroundParsingEnabled = true,
            Interval = TimeSpan.FromMinutes(minutes)
        });

        Assert.IsType<BadRequestObjectResult>(result.Result);

        using IServiceScope scope = _services.CreateScope();
        WaterfallDbContext db = scope.ServiceProvider.GetRequiredService<WaterfallDbContext>();
        Assert.Empty(db.SystemSettings);
    }

    private AdminSettingsController Controller(UserRole role, Guid? userId = null)
    {
        AdminSettingsController controller = new(_store, new FakeLogger<AdminSettingsController>());
        Guid id = userId ?? Guid.NewGuid();
        ControllerTestContext.Setup(controller, currentUserId: id);
        controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", id.ToString()), new Claim(ClaimTypes.Role, role.ToString())],
            "TestAuth"));
        return controller;
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }
}
