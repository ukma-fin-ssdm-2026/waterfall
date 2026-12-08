// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text.Json;
using System.Text.Json.Serialization;
using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Analytics;
using Waterfall.Client.Models.Auth;
using Waterfall.Client.Models.Common;
using Waterfall.Client.Models.Filters;
using Waterfall.Client.Models.Geo;
using Waterfall.Client.Models.Profile;
using Waterfall.Client.Models.SavedVacancies;
using Waterfall.Client.Models.SiteSearch;
using Waterfall.Client.Models.Vacancies;

namespace Waterfall.Client.Services;

/// <summary>
/// Згенерований на етапі компіляції JSON-серіалізатор для всіх типів шлюзу.
/// Рефлексійний System.Text.Json вимкнено в trimmed/AOT-збірках (iOS, Android Release),
/// тож кожен новий тип запиту/відповіді треба додати сюди атрибутом.
/// Сервер віддає перелічення назвою ("Djinni", не 3), тож читаємо/пишемо їх рядками.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PagedResult<VacancyDto>))]
[JsonSerializable(typeof(List<VacancyDto>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(RecommendationsResultDto))]
[JsonSerializable(typeof(MarketAnalyticsDto))]
[JsonSerializable(typeof(Waterfall.Client.Models.SystemSettings.SystemSettingsDto))]
[JsonSerializable(typeof(Waterfall.Client.Models.SystemSettings.UpdateSystemSettingsRequest))]
[JsonSerializable(typeof(GradeSalaryDto))]
[JsonSerializable(typeof(TechSalaryDto))]
[JsonSerializable(typeof(CategoryShareDto))]
[JsonSerializable(typeof(PublicationPointDto))]
[JsonSerializable(typeof(VacancyDto))]
[JsonSerializable(typeof(SiteSearchRequest))]
[JsonSerializable(typeof(List<SiteSearchRequest>))]
[JsonSerializable(typeof(SiteSearchStatusDto))]
[JsonSerializable(typeof(MultiSiteSearchRequest))]
[JsonSerializable(typeof(SiteSearchItemStatusDto))]
[JsonSerializable(typeof(List<SiteSearchItemStatusDto>))]
[JsonSerializable(typeof(MultiSiteSearchStatusDto))]
[JsonSerializable(typeof(VacancySyncItemDto))]
[JsonSerializable(typeof(List<VacancySyncItemDto>))]
[JsonSerializable(typeof(VacancySyncRequestDto))]
[JsonSerializable(typeof(VacancySyncResponseDto))]
[JsonSerializable(typeof(List<SavedVacancyDto>))]
[JsonSerializable(typeof(SavedVacancyDto))]
[JsonSerializable(typeof(SaveVacancyRequest))]
[JsonSerializable(typeof(CatalogFilterState))]
[JsonSerializable(typeof(DatabaseFilterState))]
[JsonSerializable(typeof(SiteSearchFilterState))]
[JsonSerializable(typeof(UpdateSavedNotesRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(RefreshRequest))]
[JsonSerializable(typeof(AuthResponse))]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(UserAddressDto))]
[JsonSerializable(typeof(UserStatsDto))]
[JsonSerializable(typeof(UserProgressBackupDto))]
[JsonSerializable(typeof(SavedVacancyBackupDto))]
[JsonSerializable(typeof(SearchQueryBackupDto))]
[JsonSerializable(typeof(VacancyViewBackupDto))]
[JsonSerializable(typeof(ImportProgressResultDto))]
[JsonSerializable(typeof(RecordSearchRequest))]
[JsonSerializable(typeof(RecordVacancyViewRequest))]
[JsonSerializable(typeof(CoordinatesDto))]
[JsonSerializable(typeof(GeoSyncItemDto))]
[JsonSerializable(typeof(List<GeoSyncItemDto>))]
[JsonSerializable(typeof(GeoSyncRequestDto))]
[JsonSerializable(typeof(GeoSyncResponseDto))]
[JsonSerializable(typeof(AiMessageRequest))]
[JsonSerializable(typeof(AiAnalyzeRequest))]
[JsonSerializable(typeof(AiMetaEvent))]
[JsonSerializable(typeof(AiAppliedFilter))]
[JsonSerializable(typeof(AiVacanciesEvent))]
[JsonSerializable(typeof(AiDeltaEvent))]
[JsonSerializable(typeof(AiDoneEvent))]
[JsonSerializable(typeof(AiErrorEvent))]
[JsonSerializable(typeof(AiRelevanceEvent))]
[JsonSerializable(typeof(AiRelevanceItem))]
[JsonSerializable(typeof(OpenAiChatRequest))]
[JsonSerializable(typeof(OpenAiChatMessage))]
[JsonSerializable(typeof(OpenAiToolDefinition))]
[JsonSerializable(typeof(OpenAiToolFunction))]
[JsonSerializable(typeof(OpenAiToolCall))]
[JsonSerializable(typeof(OpenAiToolCallFunction))]
[JsonSerializable(typeof(OpenAiStreamChunk))]
[JsonSerializable(typeof(OpenAiStreamChoice))]
[JsonSerializable(typeof(OpenAiStreamDelta))]
[JsonSerializable(typeof(OpenAiStreamToolCallDelta))]
[JsonSerializable(typeof(OpenAiStreamToolCallFunctionDelta))]
[JsonSerializable(typeof(SearchVacanciesToolArgs))]
[JsonSerializable(typeof(OpenAiErrorEnvelope))]
[JsonSerializable(typeof(OpenAiErrorDetail))]
internal sealed partial class ClientJsonContext : JsonSerializerContext;
