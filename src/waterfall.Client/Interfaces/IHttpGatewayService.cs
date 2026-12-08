// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Analytics;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Interfaces;

/// <summary>
/// HTTP-шлюз клієнта до Waterfall API (/api/v1). Усі помилки — <see cref="ApiException"/>.
/// </summary>
public interface IHttpGatewayService
{
    /// <summary>
    /// Сторінка каталогу; порожній <paramref name="search"/> — без фільтра.
    /// </summary>
    Task<PagedResult<VacancyDto>> GetVacanciesAsync(string? search, int page, int pageSize, CancellationToken ct = default);

    /// <summary>
    /// Сторінка каталогу вакансій із розширеними параметрами фільтрації та сортування (GET /api/v1/vacancies).
    /// </summary>
    Task<PagedResult<VacancyDto>> GetVacanciesAsync(VacancyQueryOptions options, CancellationToken ct = default);

    /// <summary>
    /// Двостороння синхронізація бази вакансій із сервером (POST /api/v1/vacancies/sync).
    /// </summary>
    Task<VacancySyncResponseDto> SyncVacanciesAsync(VacancySyncRequestDto request, CancellationToken ct = default);

    /// <summary>
    /// Персоналізовані рекомендації на основі збережених вакансій та історії пошуків.
    /// </summary>
    Task<RecommendationsResultDto> GetRecommendationsAsync(int limit = 20, CancellationToken ct = default);

    /// <summary>
    /// Ринкова аналітика вакансій (FR-003, FR-008); доступна лише для ролі Analyst.
    /// </summary>
    Task<MarketAnalyticsDto> GetMarketAnalyticsAsync(string? category = null, int months = 3, CancellationToken ct = default);

    /// <summary>Системні налаштування сервера (GET /api/v1/admin/settings); доступні лише ролі Admin.</summary>
    Task<Waterfall.Client.Models.SystemSettings.SystemSettingsDto> GetSystemSettingsAsync(CancellationToken ct = default);

    /// <summary>Змінює системні налаштування сервера (PUT /api/v1/admin/settings); лише роль Admin.</summary>
    Task<Waterfall.Client.Models.SystemSettings.SystemSettingsDto> UpdateSystemSettingsAsync(
        Waterfall.Client.Models.SystemSettings.UpdateSystemSettingsRequest request, CancellationToken ct = default);

    Task<VacancyDto> GetVacancyAsync(Guid id, CancellationToken ct = default);

    /// <summary>Запускає пошук на сайті за фільтрами (POST /api/v1/site-searches); потрібен вхід.</summary>
    Task<SiteSearchStatusDto> StartSiteSearchAsync(SiteSearchRequest request, CancellationToken ct = default);

    /// <summary>Стан пошуку на сайті: прогрес, а коли завершено — знайдені вакансії.</summary>
    Task<SiteSearchStatusDto> GetSiteSearchAsync(Guid id, CancellationToken ct = default);

    /// <summary>Запускає одночасний пошук на кількох сайтах (POST /api/v1/site-searches/batch); потрібен вхід.</summary>
    Task<MultiSiteSearchStatusDto> StartMultiSiteSearchAsync(MultiSiteSearchRequest request, CancellationToken ct = default);

    /// <summary>Стан одночасного пошуку на кількох сайтах: загальний прогрес, прогрес кожного сайту та вакансії.</summary>
    Task<MultiSiteSearchStatusDto> GetMultiSiteSearchAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<SavedVacancyDto>> GetSavedVacanciesAsync(CancellationToken ct = default);

    Task<SavedVacancyDto> SaveVacancyAsync(Guid vacancyId, string? notes = null, CancellationToken ct = default);

    /// <summary>
    /// Замінити нотатку збереженої вакансії (PUT /saved-vacancies/{vacancyId}); порожнє значення очищує її.
    /// </summary>
    Task<SavedVacancyDto> UpdateSavedNotesAsync(Guid vacancyId, string? notes, CancellationToken ct = default);

    /// <summary>
    /// Прибирає вакансію з «Обраного» за ідентифікатором вакансії
    /// (сервер приймає як id запису збереження, так і vacancyId).
    /// </summary>
    Task UnsaveVacancyAsync(Guid vacancyId, CancellationToken ct = default);

    /// <summary>
    /// Вхід; у разі успіху токен зберігається в <see cref="IAuthTokenStore"/>.
    /// </summary>
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);

    /// <summary>
    /// Реєстрація; у разі успіху токен зберігається в <see cref="IAuthTokenStore"/>.
    /// </summary>
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default);

    /// <summary>
    /// Оновлення access-JWT за refresh-токеном (THR-02); у разі успіху обидва токени зберігаються.
    /// </summary>
    Task<AuthResponse> RefreshTokenAsync(string refreshToken, CancellationToken ct = default);

    /// <summary>
    /// Вихід: відкликає серверну сесію (best-effort) і видаляє збережені токени.
    /// </summary>
    Task LogoutAsync(CancellationToken ct = default);

    /// <summary>
    /// Отримати збережену в базі адресу поточного користувача.
    /// </summary>
    Task<string?> GetProfileAddressAsync(CancellationToken ct = default);

    /// <summary>
    /// Зберегти адресу поточного користувача у базі даних (UserPersonalData).
    /// </summary>
    Task SaveProfileAddressAsync(string address, CancellationToken ct = default);

    /// <summary>
    /// Отримати географічні координати адреси з постійного геокешу сервера (GeoLocationCache).
    /// </summary>
    Task<Waterfall.Client.Models.Geo.CoordinatesDto?> GetCoordinatesAsync(string address, CancellationToken ct = default);

    /// <summary>
    /// Двостороння синхронізація геокешу з сервером (вивантаження офлайн знайдених координат та отримання нових).
    /// </summary>
    Task<Waterfall.Client.Models.Geo.GeoSyncResponseDto?> SyncGeoCacheAsync(Waterfall.Client.Models.Geo.GeoSyncRequestDto request, CancellationToken ct = default);

    /// <summary>
    /// Отримати особисту статистику активності користувача (FR-007, US-008).
    /// </summary>
    Task<Waterfall.Client.Models.Profile.UserStatsDto?> GetPersonalStatsAsync(CancellationToken ct = default);

    /// <summary>Експортувати прогрес користувача у версійований знімок (FR-013).</summary>
    Task<UserProgressBackupDto> ExportProgressAsync(CancellationToken ct = default);

    /// <summary>Злити знімок прогресу у профіль поточного користувача (FR-013).</summary>
    Task<ImportProgressResultDto> ImportProgressAsync(UserProgressBackupDto backup, CancellationToken ct = default);

    /// <summary>
    /// Записати виконаний пошуковий запит в історію (FR-007).
    /// </summary>
    Task<bool> RecordSearchAsync(string query, CancellationToken ct = default);

    /// <summary>
    /// Очистити історію пошукових запитів (FR-007).
    /// </summary>
    Task<bool> ClearSearchHistoryAsync(CancellationToken ct = default);

    /// <summary>
    /// Записати перегляд вакансії в історію (FR-007).
    /// </summary>
    Task<bool> RecordVacancyViewAsync(Guid vacancyId, CancellationToken ct = default);

    /// <summary>
    /// Зняти позначку «переглянуто» для вакансії поточного користувача.
    /// </summary>
    Task<bool> UnmarkVacancyViewAsync(Guid vacancyId, CancellationToken ct = default);

    /// <summary>
    /// Чат з ШІ-консультантом (FR-002, FR-009). Події стрімляться в міру надходження; сервер сам
    /// зберігає контекст сесії, тож <paramref name="sessionId"/> = null починає новий діалог.
    /// Помилки до початку потоку — <see cref="AiConsultantException"/> з кодом сервера
    /// (<c>RATE_LIMITED</c>, <c>LLM_UNAVAILABLE</c>, 401/403/404).
    /// </summary>
    IAsyncEnumerable<AiStreamEvent> SendAiMessageAsync(Guid? sessionId, string text, CancellationToken ct = default);

    /// <summary>
    /// Видалити сесію діалогу (очищення чату); 404 означає, що сесії вже немає.
    /// </summary>
    Task DeleteAiSessionAsync(Guid sessionId, CancellationToken ct = default);

    /// <summary>
    /// Аналіз 1–3 вакансій ШІ-консультантом (FR-010): детермінована релевантність плюс текстовий розбір.
    /// </summary>
    IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(IReadOnlyList<Guid> vacancyIds, CancellationToken ct = default);

    /// <summary>
    /// Перевіряє, що за вказаною адресою дійсно працює Waterfall API (<c>GET /api/v1/vacancies?page=1&amp;pageSize=1</c>),
    /// без передачі токена авторизації.
    /// </summary>
    Task<ServerHealthCheckResult> CheckServerHealthAsync(Uri baseAddress, CancellationToken ct = default);
}
