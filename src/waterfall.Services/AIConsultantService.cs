// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Helpers;
using Waterfall.Repository.Interfaces;
using Waterfall.Services.Configuration;
using Waterfall.Services.Exceptions;
using Waterfall.Services.Interfaces;
using Waterfall.Services.Llm;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.Common;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services;

/// <summary>
/// ШІ-консультант (FR-002, FR-009, US-005): перетворює репліку природною мовою на структурований
/// фільтр каталогу через LLM, шукає вакансії в БД, за потреби послаблює критерії (критерій 3 US-005)
/// і стрімить коротку відповідь, склад, якої обмежений лише знайденими вакансіями (FUNC-001).
/// Персональні дані користувача до LLM не потрапляють: id/email/ім'я не передаються, email і
/// телефони в тексті маскуються (THR-06).
/// </summary>
public sealed class AIConsultantService : IAIConsultantService
{
    /// <summary>Скільки найближчих вакансій показуємо, коли точних збігів немає (US-005, критерій 3).</summary>
    private const int RelaxationVacancyLimit = 3;

    /// <summary>Скільки критеріїв максимум знімаємо під час послаблення.</summary>
    private const int MaxRelaxedKeys = 3;

    /// <summary>Максимальна довжина текстового поля фільтра (збігається з обмеженнями каталогу).</summary>
    private const int MaxFilterTextLength = 100;

    /// <summary>Максимальна кількість навичок у фільтрі.</summary>
    private const int MaxSkills = 10;

    /// <summary>Максимальна довжина однієї навички.</summary>
    private const int MaxSkillLength = 50;

    /// <summary>Верхня межа досвіду в місяцях (50 років): усе більше — явна помилка моделі.</summary>
    private const int MaxExperienceMonthsBound = 600;

    /// <summary>Межа зарплати, яку приймає каталог.</summary>
    private const decimal MaxSalaryBound = 1_000_000m;

    /// <summary>
    /// Курси для порівняння зарплат у різних валютах — ті самі, що в клієнті (VacancyFilterEngine):
    /// фільтр консультанта в USD, а більшість вакансій у гривнях.
    /// </summary>
    private const decimal UahPerUsd = 41.5m;

    /// <summary>Гривень за 1 EUR (див. <see cref="UahPerUsd"/>).</summary>
    private const decimal UahPerEur = 45m;

    /// <summary>
    /// Місячна зарплата в USD, вище якої це майже напевно гривні, які модель не перевела
    /// («50к плюс» ставало 50 000 USD).
    /// </summary>
    private const decimal ImplausibleUsdSalary = 20_000m;

    /// <summary>
    /// У скільки разів більше вакансій брати з каталогу, коли є умова зарплати: каталог порівнює числа без валюти,
    /// тож бере ширшу вибірку, а точну перевірку з перерахунком робить консультант.
    /// </summary>
    private const int SalaryOverfetch = 3;

    /// <summary>Найбільша сторінка каталогу (VacancyFilterParameters.PageSize).</summary>
    private const int MaxCatalogPageSize = 100;

    /// <summary>Скільки символів опису вакансії потрапляє в промпт (короткий опис, не весь текст).</summary>
    private const int PromptDescriptionLength = 300;

    /// <summary>Скільки символів інших текстових полів вакансії (назва, компанія, локація, досвід) потрапляє в промпт.</summary>
    private const int PromptFieldLength = 150;

    /// <summary>Максимальна довжина повідомлення користувача.</summary>
    private const int MaxUserMessageLength = 1000;

    /// <summary>Скільки пошукових запитів-здогадок максимум бере консультант.</summary>
    private const int MaxQueries = 5;

    /// <summary>Максимальна довжина одного пошукового запиту-здогадки.</summary>
    private const int MaxQueryLength = 60;

    /// <summary>Максимальна довжина нечітких побажань.</summary>
    private const int MaxSoftCriteriaLength = 300;

    /// <summary>
    /// Скільки символів опису кожного кандидата читає модель під час відбору. 400 замало: у половини вакансій
    /// стільки займає вступ про компанію. 40 кандидатів × 800 символів — близько 10 тис. токенів на дешевій моделі.
    /// </summary>
    private const int RerankDescriptionLength = 800;

    /// <summary>Максимальна довжина пояснення, чому вакансію відібрано.</summary>
    private const int MaxReasonLength = 200;

    /// <summary>Скільки сторінок кожного сайту читає живий пошук щонайбільше.</summary>
    private const int MaxLivePages = 2;

    /// <summary>Довжина пошукового запиту для сайтів (обмеження SiteSearchRequest.Keywords).</summary>
    private const int MaxLiveKeywordsLength = 100;

    /// <summary>Межі налаштування CandidateLimit.</summary>
    private const int MaxCandidateLimit = 100;

    /// <summary>
    /// Ключі фільтра в сталому порядку: він визначає і порядок послаблення, і детермінованість відповіді.
    /// </summary>
    private static readonly string[] FilterKeys =
    [
        "search",
        "category_group",
        "work_format",
        "max_experience_months",
        "min_salary",
        "max_salary",
        "location",
        "skills"
    ];

    /// <summary>
    /// Ключі, що задають суть запиту (що за робота). Їх послаблюємо лише після «умов»
    /// (місто, формат, досвід, зарплата): інакше на «бухгалтер у Львові» прийшли б
    /// львівські розробники замість бухгалтерів з іншого міста.
    /// </summary>
    private static readonly HashSet<string> CoreFilterKeys = new(StringComparer.Ordinal)
    {
        "search",
        "category_group",
        "skills"
    };

    /// <summary>Дозволені значення формату роботи (закритий словник).</summary>
    private static readonly string[] WorkFormatValues = ["remote", "hybrid", "office"];

    /// <summary>Місто латиницею, як в адресах сайтів: kyiv, lviv, ivano-frankivsk.</summary>
    private static readonly Regex CitySlugPattern = new("^[a-z][a-z-]{1,29}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Слово запиту для звірки з назвою вакансії, коли відбір моделлю недоступний.</summary>
    private static readonly Regex WordPattern = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Коротші слова («C», «з», «IT») трапляються в назвах будь-де, тож за ними збіг не рахуємо.</summary>
    private const int MinTitleWordLength = 3;

    /// <summary>
    /// Початок змістовної частини опису — заголовок розділу: «Обов'язки», «Вимоги до кандидата:», «Чим займатимешся»,
    /// «Що потрібно буде робити?», «Responsibilities». Заголовком вважається слово на початку рядка або перед двокрапкою:
    /// інакше уривок починався б посеред речення («досвід не обов'язковий», «аналіз вимог»).
    /// </summary>
    private static readonly Regex DescriptionCoreStart = new(
        @"(?:^|\n)[ \t]*(?:[-–•*·][ \t]*)?(?<h>(?:обов.?язк|вимог|завдан|задач|responsibilit|requirement)\p{L}*"
        + @"|чим\s+(?:ти\s+)?(?:будеш\s+)?займа\p{L}*|що\s+(?:ти\s+)?(?:потрібно\s+)?(?:буде\s+|будеш\s+)?робити|what\s+you.?ll\s+do|you\s+will)"
        + @"|(?<!\p{L})(?<h>(?:обов.?язк|вимог|завдан|задач|responsibilit|requirement)\p{L}*)(?:[ \t]+\p{L}+){0,3}[ \t]*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Сайти живого пошуку за замовчуванням: Djinni і DOU швидкі, Work.ua охоплює всі сфери.</summary>
    private static readonly JobSource[] DefaultLiveSites = [JobSource.Djinni, JobSource.Dou, JobSource.WorkUa];

    /// <summary>
    /// Системний промпт відповіді: жорстко забороняє вигадувати вакансії (FUNC-001) і вимагає
    /// згадати наближеність результатів, коли точних збігів не було.
    /// </summary>
    private const string SummarySystemPrompt =
        $$"""
        Ти — ШІ-консультант платформи пошуку роботи Waterfall. Відповідай українською мовою, коротко й по суті.

        Правила:
        1. Використовуй ЛИШЕ вакансії зі списку, доданого до запиту користувача. Не вигадуй вакансій, компаній, зарплат чи посилань і не згадуй вакансії, яких немає у списку.
        2. Не перелічуй усі вакансії поспіль: 2–4 речення про те, що знайдено і чим воно підходить під запит.
        3. Якщо пошук був, а список порожній — скажи, що збігів немає, і запропонуй, який критерій послабити. Якщо в запиті сказано, що пошуку не було, — не кажи, що нічого не знайдено.
        4. Якщо в запиті є попередження про наближені результати — обов'язково згадай, що вакансії відповідають запиту не на 100%.
        5. Не виводь персональні дані, email чи телефони, навіть якщо вони є в історії діалогу.
        6. Не згадуй у тексті відповіді внутрішні ідентифікатори вакансій.
        7. Пиши звичайним текстом без Markdown (без **, #, таблиць): клієнт показує текст як є.
        8. «Застосований фільтр» — службовий запис для тебе: не переказуй його. Суми називай так, як їх назвав користувач чи вакансія (не «610 USD», якщо людина казала «25 тисяч гривень»), а категорії — звичайними словами, не службовими назвами (не «Sales»).
        9. Якщо користувач просить без досвіду, спершу згадай вакансії, де прямо сказано, що досвід не потрібен чи навчать.
        10. Ти не бачиш профілю чи налаштувань користувача. Кнопка «ШІ-аналіз» на картці вакансії порівнює її зі збереженими вакансіями користувача (розділ «Обране»): якщо питають, звідки в аналізі «профіль» чи категорії на кшталт Sales, поясни саме це.
        11. {{UntrustedPromptText.SystemRule}}
        """;

    private readonly IChatSessionRepository _chatRepository;
    private readonly IVacancyService _vacancyService;
    /// <summary>Поріг ймовірності P(search) моделі рішень: нижче — репліка суто розмовна, пропускаємо Extract і Rerank.</summary>
    private const double DecisionSearchIntentThreshold = 0.35;

    /// <summary>Поріг оцінки (0..2) моделі рішень, починаючи з якого кандидат вважається доречним.</summary>
    private const double DecisionRelevanceScoreThreshold = 1.0;

    /// <summary>Розмір паралельного батчу для моделі рішень: 4×10 працює ~1.5× швидше за 1×40 зі збереженням топ-5.</summary>
    private const int DecisionRerankBatchSize = 10;

    private readonly ILlmClientProvider _llmClientProvider;
    private readonly IOptions<AiConsultantOptions> _options;
    private readonly ILogger<AIConsultantService> _logger;
    private readonly ILiveVacancySearch? _liveSearch;
    private readonly IDecisionModelClient? _decisionClient;

    public AIConsultantService(
        IChatSessionRepository chatRepository,
        IVacancyService vacancyService,
        ILlmClientProvider llmClientProvider,
        IOptions<AiConsultantOptions> options,
        ILogger<AIConsultantService> logger,
        ILiveVacancySearch? liveSearch = null,
        IDecisionModelClient? decisionClient = null)
    {
        _chatRepository = chatRepository;
        _vacancyService = vacancyService;
        _llmClientProvider = llmClientProvider;
        _options = options;
        _logger = logger;
        _liveSearch = liveSearch;
        _decisionClient = decisionClient;
    }

    /// <inheritdoc />
    public async Task<AIConsultantTurn> PrepareAsync(
        Guid userId,
        Guid? sessionId,
        string text,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        string userText = text.Trim();
        if (userText.Length > MaxUserMessageLength)
        {
            throw new ArgumentException(
                $"Текст запиту не може бути довшим за {MaxUserMessageLength} символів.",
                nameof(text));
        }

        ChatSessionDB? session = null;
        if (sessionId is Guid existingSessionId)
        {
            // Чужий діалог для нас не існує (THR-12)
            session = await _chatRepository.GetSessionAsync(existingSessionId, userId, ct)
                ?? throw new ChatSessionNotFoundException(existingSessionId);
        }

        AppliedFilter previousFilter = AppliedFilter.FromJson(session?.ContextFilterJson);
        IReadOnlyList<ChatMessageDB> history = session is null
            ? Array.Empty<ChatMessageDB>()
            : await _chatRepository.GetRecentMessagesAsync(session.Id, userId, ResolveHistoryLimit(), ct);

        // Швидкий класифікатор наміру на моделі рішень (liquid/d1.3-ultra, ~0.3 с, 0 вихідних токенів):
        // для суто розмовних реплік («привіт», «дякую», «яка краща?») пропускаємо навіть Extract.
        bool chatOnlyByDecisionModel = await TryClassifyChatOnlyAsync(previousFilter, userText, ct);

        AppliedFilter filter;
        FilterExtractionResult? extraction;
        if (chatOnlyByDecisionModel)
        {
            filter = Sanitize(previousFilter.Clone());
            extraction = null;
        }
        else
        {
            // Найризикованіший крок (зовнішній LLM) виконується до створення діалогу й до першого байта SSE:
            // відмова провайдера дає клієнту звичайний 503, а не обірваний потік (REL-003)
            (filter, extraction) = await ExtractFilterAsync(previousFilter, history, userText, ct);
        }

        if (session is null)
        {
            // Порожніх діалогів не буває (data-model.md, інваріант 5): створюємо лише разом із першим запитом
            session = await _chatRepository.CreateSessionAsync(userId, filter.ToJson(), ct);
        }
        else if (!await _chatRepository.UpdateContextFilterAsync(session.Id, userId, filter.ToJson(), ct))
        {
            throw new ChatSessionNotFoundException(session.Id);
        }

        if (await _chatRepository.AddUserMessageAsync(session.Id, userId, userText, ct) is null)
        {
            throw new ChatSessionNotFoundException(session.Id);
        }

        // Шукаємо, лише коли є що шукати і репліка справді про пошук. Без жодного критерію («привіт», «що ти вмієш?»)
        // раніше показувалися п'ять найсвіжіших випадкових вакансій, а на «гарного вечора» чи «дякую» діалог
        // повторював останній пошук і відповідав «точних збігів не знайдено» (живий прогін 08.12.2026)
        bool search = !chatOnlyByDecisionModel && !filter.IsEmpty && !IsChatOnly(extraction, previousFilter, filter);

        // Кандидати з бази: фільтр діалогу й кожен пошуковий запит-здогадка (дешево, без LLM)
        List<VacancyDto> candidates = search ? await CollectCandidatesAsync(filter, ct) : [];

        // Чи йти на сайти, вирішує кількість саме доречних вакансій, а не знайдених за словами:
        // п'ять випадкових збігів на «водій у Львові» — не привід не шукати далі. Тож спершу відбір моделлю
        SearchOutcome? outcome = search ? null : SearchOutcome.NotSearched;
        int relevantCount = candidates.Count;
        if (search && CanSearchLive(filter) && candidates.Count > 0)
        {
            outcome = await FinishSearchAsync(filter, userText, candidates, ct);
            // Без відбору моделлю (тайм-аут) неперевірені кандидати не рахуються доречними: лише збіги за назвою
            relevantCount = outcome.Exact ? outcome.RelevantCount ?? outcome.Vacancies.Count : 0;
        }

        LiveSearchPlan? livePlan = search ? PlanLiveSearch(filter, extraction, relevantCount) : null;
        if (livePlan is not null)
        {
            // Живий пошук триває десятки секунд, тож він іде вже в потоці SSE з подіями status
            _logger.LogInformation(
                "ШІ-консультант: діалог {SessionId}, у базі {CandidateCount} кандидатів, доречних {RelevantCount} — шукаємо на сайтах ({SiteCount})",
                session.Id,
                candidates.Count,
                relevantCount,
                livePlan.Sites.Count);

            return new AIConsultantTurn
            {
                SessionId = session.Id,
                UserId = userId,
                Filter = filter,
                PendingLiveSearch = livePlan,
                History = history,
                UserText = userText
            };
        }

        outcome ??= await FinishSearchAsync(filter, userText, candidates, ct);

        _logger.LogInformation(
            "ШІ-консультант: діалог {SessionId}, кандидатів {CandidateCount}, показано {VacancyCount}, точних збігів {Exact}, знято критеріїв {RelaxedCount}",
            session.Id,
            candidates.Count,
            outcome.Vacancies.Count,
            outcome.Exact,
            outcome.Relaxed.Count);

        return new AIConsultantTurn
        {
            SessionId = session.Id,
            UserId = userId,
            Filter = filter,
            Vacancies = outcome.Vacancies,
            Exact = outcome.Exact,
            Relaxed = outcome.Relaxed,
            Disclaimer = outcome.Disclaimer,
            History = history,
            UserText = userText,
            SummaryPrompt = BuildSummaryPrompt(history, userText, filter, outcome)
        };
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AIConsultantStreamItem> StreamAnswerAsync(
        AIConsultantTurn turn,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);

        IReadOnlyList<ChatMessage> summaryPrompt = turn.SummaryPrompt;
        IReadOnlyList<VacancyDto> shown = turn.Vacancies;

        if (turn.PendingLiveSearch is LiveSearchPlan plan)
        {
            yield return new AIConsultantStatus(DescribeLiveSearchStart(plan));

            List<VacancyDto> found = [];
            if (_liveSearch is not null)
            {
                await using IAsyncEnumerator<LiveSearchProgress> progress =
                    _liveSearch.SearchAsync(turn.UserId, plan, ct).GetAsyncEnumerator(ct);
                while (await TryReadNextAsync(progress, ct) is LiveSearchProgress step)
                {
                    yield return new AIConsultantStatus(step.Message);
                    if (step.Completed)
                    {
                        found.AddRange(step.Vacancies ?? []);
                        break;
                    }
                }
            }

            // Знайдене на сайтах уже в базі: збираємо кандидатів заново тими самими запитами й додаємо решту знайденого
            List<VacancyDto> candidates = await CollectCandidatesAsync(turn.Filter, ct);
            AddLiveResults(candidates, found, turn.Filter);
            candidates = MergeCrossSiteDuplicates(candidates);
            if (candidates.Count > 0 && !turn.Filter.IsEmpty)
            {
                yield return new AIConsultantStatus("Відбираю найкращі вакансії за описами…");
            }

            SearchOutcome outcome = await FinishSearchAsync(turn.Filter, turn.UserText, candidates, ct);
            _logger.LogInformation(
                "ШІ-консультант: діалог {SessionId}, після пошуку на сайтах кандидатів {CandidateCount}, показано {VacancyCount}",
                turn.SessionId,
                candidates.Count,
                outcome.Vacancies.Count);

            shown = outcome.Vacancies;
            summaryPrompt = BuildSummaryPrompt(turn.History, turn.UserText, turn.Filter, outcome);
            yield return new AIConsultantVacancies(outcome.Vacancies, outcome.Exact, outcome.Relaxed, outcome.Disclaimer);
        }

        IChatClient client = _llmClientProvider.GetClient(LlmRole.Chat);
        StringBuilder answer = new();

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(summaryPrompt, cancellationToken: ct))
        {
            string? chunk = update.Text;
            if (string.IsNullOrEmpty(chunk))
            {
                continue;
            }

            answer.Append(chunk);
            yield return new AIConsultantDelta(chunk);
        }

        // Останній елемент потоку фіксує рівно ті вакансії, які вже пішли клієнту (FUNC-001)
        long? messageId = await _chatRepository.AddAssistantMessageAsync(
            turn.SessionId,
            turn.UserId,
            answer.ToString(),
            shown.Select(vacancy => vacancy.Id).ToList(),
            ct);

        if (messageId is null)
        {
            throw new InvalidOperationException(
                "Діалог було видалено під час формування відповіді ШІ — зберегти відповідь неможливо.");
        }

        yield return new AIConsultantCompleted(messageId.Value);
    }

    /// <inheritdoc />
    public Task<bool> DeleteSessionAsync(Guid sessionId, Guid userId, CancellationToken ct = default)
        => _chatRepository.DeleteSessionAsync(sessionId, userId, ct);

    /// <summary>
    /// Витягнути фільтр із нового повідомлення з урахуванням попереднього фільтра та історії діалогу.
    /// </summary>
    private async Task<(AppliedFilter Filter, FilterExtractionResult? Extraction)> ExtractFilterAsync(
        AppliedFilter previousFilter,
        IReadOnlyList<ChatMessageDB> history,
        string userText,
        CancellationToken ct)
    {
        IChatClient client = _llmClientProvider.GetClient(LlmRole.Extract);

        List<ChatMessage> messages = [new ChatMessage(ChatRole.System, BuildExtractionPrompt(previousFilter))];
        foreach (ChatMessageDB message in history)
        {
            messages.Add(new ChatMessage(
                message.Author == ChatMessageAuthor.User ? ChatRole.User : ChatRole.Assistant,
                SensitiveTextMasker.Mask(message.Content)));
        }

        messages.Add(new ChatMessage(ChatRole.User, SensitiveTextMasker.Mask(userText)));

        FilterExtractionResult? extraction;
        try
        {
            ChatResponse<FilterExtractionResult> response =
                await client.GetResponseAsync<FilterExtractionResult>(messages, cancellationToken: ct);

            // Result розбирає JSON ліниво: невалідна відповідь провайдера падає саме тут
            extraction = response.Result;
        }
        catch (LlmUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Провайдер відповів, але не JSON: на репліку не про роботу («ти дурак?» посеред діалогу) модель
            // інколи просто відповідає текстом. ШІ працює, тож це не відмова (раніше — хибне «ШІ недоступний», 503):
            // нових критеріїв немає, лишаємо фільтр діалогу, а відповідь напише модель ролі Chat
            _logger.LogWarning(exception, "Витяг фільтра ШІ-консультанта не дав JSON; лишаємо попередній фільтр діалогу");
            extraction = null;
        }

        if (extraction is null)
        {
            _logger.LogWarning("LLM не повернула структурований фільтр; лишаємо попередній фільтр діалогу");
            return (MergeWithPrevious(previousFilter, new FilterExtractionResult()), null);
        }

        return (MergeWithPrevious(previousFilter, extraction), extraction);
    }

    /// <summary>
    /// Злити новий фільтр із попереднім: уточнення змінює лише ті поля, про які йдеться в повідомленні,
    /// решта лишається з попереднього кроку діалогу (US-005, критерій 2).
    /// </summary>
    private static AppliedFilter MergeWithPrevious(AppliedFilter previous, FilterExtractionResult extraction)
    {
        AppliedFilter merged = previous.Clone();

        if (!string.IsNullOrWhiteSpace(extraction.Search))
        {
            merged.Search = extraction.Search;
        }

        if (!string.IsNullOrWhiteSpace(extraction.CategoryGroup))
        {
            merged.CategoryGroup = extraction.CategoryGroup;
        }

        if (extraction.WorkFormat is { Length: > 0 })
        {
            merged.WorkFormat = extraction.WorkFormat;
        }

        if (extraction.MaxExperienceMonths is not null)
        {
            merged.MaxExperienceMonths = extraction.MaxExperienceMonths;
        }

        if (extraction.MinSalary is not null)
        {
            merged.MinSalary = extraction.MinSalary;
        }

        if (extraction.MaxSalary is not null)
        {
            merged.MaxSalary = extraction.MaxSalary;
        }

        if (!string.IsNullOrWhiteSpace(extraction.Location))
        {
            merged.Location = extraction.Location;
        }

        if (extraction.Skills is { Length: > 0 })
        {
            merged.Skills = extraction.Skills;
        }

        if (extraction.Queries is { Length: > 0 })
        {
            merged.Queries = extraction.Queries;
        }

        if (!string.IsNullOrWhiteSpace(extraction.SoftCriteria))
        {
            merged.SoftCriteria = extraction.SoftCriteria;
        }
        else if (IsNewTopic(previous, extraction))
        {
            // Нова посада чи сфера: старі нечіткі побажання до неї не стосуються («пайка рису, робота в підвалі»
            // з пошуку збиральника дронів прилипли до автомеханіка, живий прогін 08.12.2026)
            merged.SoftCriteria = null;
        }

        if (!string.IsNullOrWhiteSpace(extraction.CitySlug))
        {
            merged.CitySlug = extraction.CitySlug;
        }

        foreach (string key in extraction.Clear ?? [])
        {
            ClearKey(merged, key);
        }

        return Sanitize(merged);
    }

    /// <summary>
    /// Чи змінилася суть пошуку: нові пошуковий рядок чи запити-здогадки не мають жодного спільного слова з попередніми
    /// («збиральник дронів» → «автомеханік»). Уточнення тієї самої посади («кухар» → «кухар у ресторан») — не нова тема.
    /// </summary>
    private static bool IsNewTopic(AppliedFilter previous, FilterExtractionResult extraction)
    {
        HashSet<string> before = TopicWords([previous.Search, .. previous.Queries ?? []]);
        HashSet<string> after = TopicWords([extraction.Search, .. extraction.Queries ?? []]);
        return before.Count > 0 && after.Count > 0 && !before.Overlaps(after);
    }

    private static HashSet<string> TopicWords(IEnumerable<string?> terms) =>
        terms
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .SelectMany(term => WordPattern.Matches(term!).Select(match => match.Value.ToLowerInvariant()))
            .Where(word => word.Length >= MinTitleWordLength)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Репліка не про пошук: модель витягу позначила її як "chat" (або взагалі не дала JSON) і фільтр діалогу не змінився.
    /// Якщо фільтр змінився («а від 20 тисяч?»), шукаємо, хоч би що сказала модель.
    /// </summary>
    private static bool IsChatOnly(FilterExtractionResult? extraction, AppliedFilter previous, AppliedFilter current)
    {
        bool chat = extraction is null
            || string.Equals(extraction.Intent?.Trim(), "chat", StringComparison.OrdinalIgnoreCase);
        return chat && string.Equals(Sanitize(previous).ToJson(), current.ToJson(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Прибрати критерій фільтра за його ключем (невалідні ключі ігноруються).
    /// </summary>
    private static void ClearKey(AppliedFilter filter, string? key)
    {
        switch (key?.Trim().ToLowerInvariant())
        {
            case "search":
                filter.Search = null;
                break;
            case "category_group":
                filter.CategoryGroup = null;
                break;
            case "work_format":
                filter.WorkFormat = null;
                break;
            case "max_experience_months":
                filter.MaxExperienceMonths = null;
                break;
            case "min_salary":
                filter.MinSalary = null;
                break;
            case "max_salary":
                filter.MaxSalary = null;
                break;
            case "location":
                filter.Location = null;
                filter.CitySlug = null;
                break;
            case "queries":
                filter.Queries = null;
                break;
            case "soft_criteria":
                filter.SoftCriteria = null;
                break;
            case "skills":
                filter.Skills = null;
                break;
        }
    }

    /// <summary>
    /// Серверна валідація фільтра: модель може повернути категорію поза словником, від'ємну зарплату
    /// чи невідомий формат роботи — такі значення не повинні потрапити ні в БД, ні в каталог.
    /// </summary>
    private static AppliedFilter Sanitize(AppliedFilter filter)
    {
        AppliedFilter sanitized = new()
        {
            Search = NormalizeText(filter.Search, MaxFilterTextLength),
            CategoryGroup = NormalizeCategoryGroup(filter.CategoryGroup),
            WorkFormat = NormalizeWorkFormat(filter.WorkFormat),
            MaxExperienceMonths = NormalizeExperience(filter.MaxExperienceMonths),
            MinSalary = NormalizeSalary(filter.MinSalary),
            MaxSalary = NormalizeSalary(filter.MaxSalary),
            Location = NormalizeText(filter.Location, MaxFilterTextLength),
            Skills = NormalizeSkills(filter.Skills),
            Queries = NormalizeQueries(filter.Queries),
            SoftCriteria = NormalizeText(filter.SoftCriteria, MaxSoftCriteriaLength),
            CitySlug = NormalizeCitySlug(filter.CitySlug)
        };

        if (sanitized.MinSalary is decimal minSalary
            && sanitized.MaxSalary is decimal maxSalary
            && minSalary > maxSalary)
        {
            // Модель інколи плутає межі: мінімум — те, що користувач просив явно, верхню межу відкидаємо
            sanitized.MaxSalary = null;
        }

        return sanitized;
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength].TrimEnd();
    }

    private static string? NormalizeCategoryGroup(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return CategoryGroups.All.FirstOrDefault(
            category => string.Equals(category, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<string>? NormalizeWorkFormat(IReadOnlyList<string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        HashSet<string> normalized = [];
        foreach (string value in values)
        {
            string token = value?.Trim().ToLowerInvariant() ?? string.Empty;
            if (WorkFormatValues.Contains(token, StringComparer.Ordinal))
            {
                normalized.Add(token);
            }
        }

        return normalized.Count == 0
            ? null
            : WorkFormatValues.Where(normalized.Contains).ToArray();
    }

    private static int? NormalizeExperience(int? months)
    {
        if (months is null or < 0)
        {
            return null;
        }

        return Math.Min(months.Value, MaxExperienceMonthsBound);
    }

    private static decimal? NormalizeSalary(decimal? salary)
    {
        if (salary is null or < 0)
        {
            return null;
        }

        // Фільтр у USD на місяць. Понад ImplausibleUsdSalary — гривні, які модель не перевела
        // (живий прогін 08.12.2026: «зарплата 50к плюс» стало 50 000 USD)
        decimal usd = salary.Value > ImplausibleUsdSalary
            ? Math.Round(salary.Value / UahPerUsd)
            : salary.Value;
        return Math.Min(usd, MaxSalaryBound);
    }

    /// <summary>Зарплата вакансії в USD за курсами клієнта; без валюти — гривні, як у каталозі.</summary>
    private static decimal ToUsd(decimal amount, string? currency) =>
        (currency ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "USD" or "$" => amount,
            "EUR" or "€" => amount * UahPerEur / UahPerUsd,
            _ => amount / UahPerUsd
        };

    /// <summary>
    /// Чи підходить вакансія під межі зарплати фільтра (у USD) — та сама логіка, що в каталозі
    /// (мінімум: хоч одна межа вакансії не нижча; максимум: хоч одна не вища), але з перерахунком валют.
    /// Вакансію без зарплати умова зарплати відсіює, як і каталог.
    /// </summary>
    private static bool FitsSalary(VacancyDto vacancy, decimal? minUsd, decimal? maxUsd)
    {
        decimal? low = vacancy.SalaryMin is decimal min ? ToUsd(min, vacancy.Currency) : null;
        decimal? high = vacancy.SalaryMax is decimal max ? ToUsd(max, vacancy.Currency) : null;
        if (minUsd is decimal from && !(low >= from || high >= from))
        {
            return false;
        }

        return maxUsd is not decimal to || high <= to || low <= to;
    }

    private static IReadOnlyList<string>? NormalizeSkills(IReadOnlyList<string>? skills)
    {
        if (skills is null || skills.Count == 0)
        {
            return null;
        }

        List<string> normalized = [];
        foreach (string skill in skills)
        {
            string trimmed = skill?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                continue;
            }

            trimmed = trimmed.Length <= MaxSkillLength ? trimmed : trimmed[..MaxSkillLength].TrimEnd();
            if (!normalized.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                normalized.Add(trimmed);
            }

            if (normalized.Count == MaxSkills)
            {
                break;
            }
        }

        return normalized.Count == 0 ? null : normalized;
    }

    private static IReadOnlyList<string>? NormalizeQueries(IReadOnlyList<string>? queries)
    {
        if (queries is null || queries.Count == 0)
        {
            return null;
        }

        List<string> normalized = [];
        foreach (string query in queries)
        {
            string? cleaned = NormalizeText(query, MaxQueryLength);
            if (cleaned is not null && !normalized.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
            {
                normalized.Add(cleaned);
            }

            if (normalized.Count == MaxQueries)
            {
                break;
            }
        }

        return normalized.Count == 0 ? null : normalized;
    }

    private static string? NormalizeCitySlug(string? value)
    {
        string? slug = value?.Trim().ToLowerInvariant();
        return slug is not null && CitySlugPattern.IsMatch(slug) ? slug : null;
    }

    private int ResolveShownCount() => Math.Clamp(_options.Value.MaxVacancies, 1, 20);

    private int ResolveCandidateLimit() => Math.Clamp(_options.Value.CandidateLimit, ResolveShownCount(), MaxCandidateLimit);

    /// <summary>
    /// Кандидати з бази без LLM: за фільтром діалогу (якщо в ньому є суть запиту — пошук, категорія чи навички)
    /// і за кожним пошуковим запитом-здогадкою з тими самими умовами (формат, досвід, зарплата, місто),
    /// але без навичок і категорії, які запит замінює. Ліміт ділиться між пошуками, щоб перший не витіснив решту.
    /// </summary>
    private async Task<List<VacancyDto>> CollectCandidatesAsync(AppliedFilter filter, CancellationToken ct, bool queriesFirst = false)
    {
        int limit = ResolveCandidateLimit();
        if (filter.IsEmpty)
        {
            // Без жодного критерію відбирати нема за чим: досить кількох найсвіжіших
            PagedResult<VacancyDto> latest = await _vacancyService.GetAllAsync(BuildParameters(filter, ResolveShownCount()), ct);
            return latest.Items.ToList();
        }

        List<AppliedFilter> searches = [];
        // «Other» — збірна категорія для всього, чого немає в довіднику, а не суть запиту: пошук «будь-що з Other
        // у Житомирі» заповнював кандидатів слюсарями й піцайоло замість електриків (живий прогін 08.12.2026)
        bool hasCore = !string.IsNullOrWhiteSpace(filter.Search)
            || (!string.IsNullOrWhiteSpace(filter.CategoryGroup) && filter.CategoryGroup != CategoryGroups.Other)
            || filter.Skills is { Count: > 0 };
        IReadOnlyList<string> queries = filter.Queries ?? [];

        // Самі умови без суті й без запитів-здогадок (наприклад, «щось віддалено») — теж пошук
        if (hasCore || queries.Count == 0)
        {
            searches.Add(filter);
        }

        foreach (string query in queries)
        {
            AppliedFilter byQuery = filter.Clone();
            byQuery.Search = query;
            byQuery.Skills = null;
            byQuery.CategoryGroup = null;
            searches.Add(byQuery);
        }

        if (queriesFirst && searches.Count > 1 && ReferenceEquals(searches[0], filter))
        {
            searches.RemoveAt(0);
            searches.Add(filter);
        }

        int perSearch = Math.Max(ResolveShownCount(), limit / searches.Count);
        bool bySalary = filter.MinSalary is not null || filter.MaxSalary is not null;
        int fetch = bySalary ? Math.Min(perSearch * SalaryOverfetch, MaxCatalogPageSize) : perSearch;
        List<VacancyDto> candidates = [];
        HashSet<Guid> seen = [];
        foreach (AppliedFilter search in searches)
        {
            if (candidates.Count >= limit)
            {
                break;
            }

            PagedResult<VacancyDto> found = await _vacancyService.GetAllAsync(BuildParameters(search, fetch), ct);
            IEnumerable<VacancyDto> items = bySalary
                ? found.Items.Where(vacancy => FitsSalary(vacancy, search.MinSalary, search.MaxSalary)).Take(perSearch)
                : found.Items;
            AddDistinct(candidates, seen, items, limit);
        }

        return MergeCrossSiteDuplicates(candidates);
    }

    /// <summary>
    /// Та сама вакансія буває на кількох сайтах (Work.ua і Robota.ua) чи викладена двічі: однакові назва й компанія.
    /// Лишаємо одну копію на місці першої — з довшим описом, бо Work.ua зі списку дає лише уривок.
    /// </summary>
    private static List<VacancyDto> MergeCrossSiteDuplicates(List<VacancyDto> candidates)
    {
        List<VacancyDto> merged = [];
        Dictionary<string, int> positions = new(StringComparer.Ordinal);
        foreach (VacancyDto vacancy in candidates)
        {
            string key = DuplicateKey(vacancy);
            if (!positions.TryGetValue(key, out int position))
            {
                positions[key] = merged.Count;
                merged.Add(vacancy);
            }
            else if ((vacancy.Description?.Length ?? 0) > (merged[position].Description?.Length ?? 0))
            {
                merged[position] = vacancy;
            }
        }

        return merged;
    }

    private static string DuplicateKey(VacancyDto vacancy) =>
        NormalizeForKey(vacancy.Title) + " | " + NormalizeForKey(vacancy.Company);

    private static string NormalizeForKey(string? text) =>
        string.Join(' ', (text ?? string.Empty).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void AddDistinct(List<VacancyDto> target, HashSet<Guid> seen, IEnumerable<VacancyDto> items, int limit)
    {
        foreach (VacancyDto vacancy in items)
        {
            if (target.Count >= limit)
            {
                return;
            }

            if (seen.Add(vacancy.Id))
            {
                target.Add(vacancy);
            }
        }
    }

    /// <summary>
    /// Знайдене на сайтах, чого не дав повторний пошук у базі (сайт шукає за своїми правилами):
    /// лише активні вакансії, що не суперечать формату роботи з фільтра.
    /// </summary>
    private void AddLiveResults(List<VacancyDto> candidates, IReadOnlyList<VacancyDto> found, AppliedFilter filter)
    {
        int limit = ResolveCandidateLimit();
        HashSet<Guid> seen = candidates.Select(vacancy => vacancy.Id).ToHashSet();
        WorkFormat? wanted = ToWorkFormatFlags(filter.WorkFormat);
        AddDistinct(
            candidates,
            seen,
            found.Where(vacancy => vacancy.IsActive
                && (wanted is not WorkFormat formats || vacancy.WorkFormat == WorkFormat.None || (vacancy.WorkFormat & formats) != 0)),
            limit);
    }

    /// <summary>
    /// Що показати з кандидатів: немає жодного — послаблення критеріїв (US-005, критерій 3);
    /// інакше — відбір моделлю за описами (без критеріїв — останні вакансії як є).
    /// </summary>
    private async Task<SearchOutcome> FinishSearchAsync(
        AppliedFilter filter,
        string userText,
        IReadOnlyList<VacancyDto> candidates,
        CancellationToken ct)
    {
        int shownCount = ResolveShownCount();
        if (candidates.Count == 0)
        {
            // Порожній каталог без критеріїв — не привід вигадувати «послаблення»
            return filter.IsEmpty
                ? new SearchOutcome(Array.Empty<VacancyDto>(), true, Array.Empty<string>(), null)
                : await RelaxAsync(filter, ct);
        }

        // Відбір і тоді, коли кандидатів небагато: пошук за словами може принести двох архітекторів на запит
        // «junior Python», і без перевірки моделлю вони пішли б користувачу як точний збіг
        if (filter.IsEmpty)
        {
            return new SearchOutcome(candidates.Take(shownCount).ToList(), true, Array.Empty<string>(), null);
        }

        IReadOnlyList<(VacancyDto Vacancy, string? Reason)>? picked = await RerankAsync(filter, userText, candidates, shownCount, ct);
        if (picked is null)
        {
            return BuildUnrankedOutcome(filter, candidates, shownCount);
        }

        if (picked.Count == 0)
        {
            return new SearchOutcome(
                candidates.Take(shownCount).ToList(),
                false,
                Array.Empty<string>(),
                "Жодна знайдена вакансія не відповідає всім побажанням повністю; показано найближчі за пошуком.");
        }

        Dictionary<Guid, string> reasons = picked
            .Where(pick => pick.Reason is not null)
            .ToDictionary(pick => pick.Vacancy.Id, pick => pick.Reason!);
        return new SearchOutcome(picked.Select(pick => pick.Vacancy).ToList(), true, Array.Empty<string>(), null, reasons);
    }

    /// <summary>
    /// Відбір моделлю недоступний (тайм-аут, відмова провайдера), тож кандидатів ніхто не перевірив. Першими йдуть ті,
    /// у чиїй назві є всі слова пошукового рядка чи одного із запитів-здогадок, а не перші за пошуком: інакше на
    /// «електрик у Житомирі» показувало слюсаря й піцайоло з відповіддю «вакансій не знайдено» (живий прогін 08.12.2026).
    /// Доречними вважаються лише такі збіги за назвою: без жодного результат неточний, і консультант іде на сайти.
    /// </summary>
    private static SearchOutcome BuildUnrankedOutcome(AppliedFilter filter, IReadOnlyList<VacancyDto> candidates, int shownCount)
    {
        List<string[]> terms = TitleTerms(filter);
        if (terms.Count == 0)
        {
            // Немає слів, з якими звірити назву (наприклад, лише навички й формат): порядок пошуку, як до відбору
            return new SearchOutcome(candidates.Take(shownCount).ToList(), true, Array.Empty<string>(), null);
        }

        List<VacancyDto> matching = [];
        List<VacancyDto> rest = [];
        foreach (VacancyDto vacancy in candidates)
        {
            (TitleMatches(vacancy.Title, terms) ? matching : rest).Add(vacancy);
        }

        List<VacancyDto> shown = matching.Concat(rest).Take(shownCount).ToList();
        if (matching.Count == 0)
        {
            return new SearchOutcome(
                shown,
                false,
                Array.Empty<string>(),
                "Не вдалося перевірити вакансії за описами, і жодна назва не збігається із запитом; показано найближчі за пошуком.");
        }

        return new SearchOutcome(shown, true, Array.Empty<string>(), null, RelevantCount: Math.Min(matching.Count, shownCount));
    }

    /// <summary>Слова пошукового рядка й кожного запиту-здогадки окремо (без коротких).</summary>
    private static List<string[]> TitleTerms(AppliedFilter filter) =>
        new[] { filter.Search }
            .Concat(filter.Queries ?? [])
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Select(term => WordPattern.Matches(term!)
                .Select(match => match.Value)
                .Where(word => word.Length >= MinTitleWordLength)
                .ToArray())
            .Where(words => words.Length > 0)
            .ToList();

    /// <summary>Назва містить усі слова хоча б одного запиту: «Технік-електрик» на «електрик», але не «Слюсар».</summary>
    private static bool TitleMatches(string? title, List<string[]> terms) =>
        !string.IsNullOrEmpty(title)
        && terms.Any(words => words.All(word => title.Contains(word, StringComparison.OrdinalIgnoreCase)));

    private async Task<bool> TryClassifyChatOnlyAsync(AppliedFilter previousFilter, string userText, CancellationToken ct)
    {
        if (_decisionClient is null)
        {
            return false;
        }

        string state = $"Active search filter in dialogue: {previousFilter.ToJson()}\nLatest user message: {SensitiveTextMasker.Mask(userText)}";
        try
        {
            double? searchProb = await _decisionClient.ClassifySearchIntentProbabilityAsync(state, ct);
            if (searchProb is double p)
            {
                _logger.LogInformation(
                    "Decision model intent check: P(search)={SearchProbability:F3} (threshold={Threshold:F2})",
                    p,
                    DecisionSearchIntentThreshold);
                return p < DecisionSearchIntentThreshold;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Decision model intent check failed; falling back to Extract");
        }

        return false;
    }

    /// <summary>
    /// Відбір кандидатів: спочатку одним проходом моделі рішень (<see cref="IDecisionModelClient"/>,
    /// наприклад <c>liquid/d1.3-ultra</c>), а за її відсутності/збою — генеративною моделлю (<see cref="LlmRole.Rerank"/>).
    /// </summary>
    private async Task<IReadOnlyList<(VacancyDto Vacancy, string? Reason)>?> RerankAsync(
        AppliedFilter filter,
        string userText,
        IReadOnlyList<VacancyDto> candidates,
        int take,
        CancellationToken ct)
    {
        IReadOnlyList<(VacancyDto Vacancy, string? Reason)>? byDecision =
            await TryRerankWithDecisionModelAsync(filter, userText, candidates, take, ct);
        if (byDecision is not null)
        {
            return byDecision;
        }

        List<ChatMessage> messages =
        [
            new ChatMessage(ChatRole.System, BuildRerankSystemPrompt(take)),
            new ChatMessage(ChatRole.User, BuildRerankUserPrompt(filter, userText, candidates))
        ];

        RerankResult? result;
        try
        {
            IChatClient client = _llmClientProvider.GetClient(LlmRole.Rerank);
            ChatResponse<RerankResult> response = await client.GetResponseAsync<RerankResult>(messages, cancellationToken: ct);
            result = response.Result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Відбір кандидатів ШІ-консультанта не вдався; показуємо кандидатів без відбору");
            return null;
        }

        if (result?.Picks is null)
        {
            return null;
        }

        List<(VacancyDto Vacancy, string? Reason)> picked = [];
        HashSet<int> used = [];
        foreach (RerankPick? pick in result.Picks)
        {
            // Номер поза переліком чи повтор — помилка моделі; такий вибір пропускаємо
            if (pick is null || pick.Index < 1 || pick.Index > candidates.Count || !used.Add(pick.Index))
            {
                continue;
            }

            string? reason = string.IsNullOrWhiteSpace(pick.Reason)
                ? null
                : UntrustedPromptText.Field(pick.Reason, MaxReasonLength);
            picked.Add((candidates[pick.Index - 1], reason));
            if (picked.Count == take)
            {
                break;
            }
        }

        // Модель щось обрала, але жодного валідного номера — не вважаємо це «нічого не підходить»
        return result.Picks.Length > 0 && picked.Count == 0 ? null : picked;
    }

    private async Task<IReadOnlyList<(VacancyDto Vacancy, string? Reason)>?> TryRerankWithDecisionModelAsync(
        AppliedFilter filter,
        string userText,
        IReadOnlyList<VacancyDto> candidates,
        int take,
        CancellationToken ct)
    {
        if (_decisionClient is null || candidates.Count == 0)
        {
            return null;
        }

        // Паралельний fan-out батчами по DecisionRerankBatchSize (наприклад, 4×10):
        // оцінки за шкалою 0..2 калібровані абсолютно, тому батчі можна об'єднувати напряму,
        // а фінальні 5 кандидатів додатково порівнює й пояснює головна модель ролі Chat.
        List<Task<IReadOnlyList<(VacancyDto Vacancy, DecisionScoreResult Score)>?>> batchTasks = [];
        for (int offset = 0; offset < candidates.Count; offset += DecisionRerankBatchSize)
        {
            int count = Math.Min(DecisionRerankBatchSize, candidates.Count - offset);
            List<VacancyDto> slice = new(count);
            for (int i = 0; i < count; i++)
            {
                slice.Add(candidates[offset + i]);
            }

            batchTasks.Add(ScoreDecisionBatchAsync(filter, userText, slice, ct));
        }

        IReadOnlyList<(VacancyDto Vacancy, DecisionScoreResult Score)>?[] batchResults;
        try
        {
            batchResults = await Task.WhenAll(batchTasks);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Decision model rerank failed; falling back to generative Rerank");
            return null;
        }

        if (batchResults.Any(batch => batch is null))
        {
            return null;
        }

        List<(VacancyDto Vacancy, string? Reason)> picked = batchResults
            .SelectMany(batch => batch!)
            .Where(item => item.Score.Score >= DecisionRelevanceScoreThreshold)
            .OrderByDescending(item => item.Score.Score)
            .ThenByDescending(item => item.Score.StrongProbability)
            .Take(take)
            .Select(item =>
            {
                int pct = (int)Math.Round(Math.Clamp(item.Score.Score / 2.0, 0.0, 1.0) * 100);
                return (item.Vacancy, (string?)$"Оцінка відповідності (decision model): {pct}%");
            })
            .ToList();

        return picked;
    }

    private async Task<IReadOnlyList<(VacancyDto Vacancy, DecisionScoreResult Score)>?> ScoreDecisionBatchAsync(
        AppliedFilter filter,
        string userText,
        IReadOnlyList<VacancyDto> batch,
        CancellationToken ct)
    {
        string state = BuildRerankUserPrompt(filter, userText, batch);
        List<(string Key, string Instructions)> questions = new(batch.Count);
        Dictionary<string, int> indexByKey = new(batch.Count, StringComparer.Ordinal);
        for (int i = 0; i < batch.Count; i++)
        {
            string key = $"c{i + 1}";
            indexByKey[key] = i;
            string title = UntrustedPromptText.Field(batch[i].Title, PromptFieldLength, "—");
            string company = UntrustedPromptText.Field(batch[i].Company, PromptFieldLength, "—");
            questions.Add((
                key,
                $"Fit of candidate #{i + 1} ({title} at {company}) for the user's request & constraints?"));
        }

        IReadOnlyList<DecisionScoreResult>? scores = await _decisionClient!.ScoreCandidatesAsync(state, questions, ct);
        if (scores is null)
        {
            return null;
        }

        List<(VacancyDto Vacancy, DecisionScoreResult Score)> mapped = new(scores.Count);
        foreach (DecisionScoreResult score in scores)
        {
            if (indexByKey.TryGetValue(score.Key, out int idx))
            {
                mapped.Add((batch[idx], score));
            }
        }

        return mapped;
    }

    private static string BuildRerankSystemPrompt(int take) =>
        $$"""
        Ти відбираєш вакансії для користувача платформи пошуку роботи Waterfall.
        У запиті є повідомлення користувача, його нечіткі побажання й умови, а також пронумерований перелік кандидатів.
        Поверни JSON {"picks":[{"index":номер,"reason":"..."}]}: до {{take}} найкращих кандидатів за спаданням відповідності.

        Правила:
        1. Оцінюй, наскільки вакансія справді відповідає запиту й побажанням за назвою та описом, а не лише за збігом слів.
        2. Не обирай вакансій, які явно суперечать умовам користувача (формат роботи, місто, досвід, зарплата).
        3. Вище став вакансії, де умова підтверджена явно (досвід 0 міс. чи «навчимо» на запит без досвіду, зарплата в межах), ніж ті, де її не вказано.
        4. Порядок у переліку нічого не означає: не бери перших кандидатів лише тому, що вони перші.
        5. index — лише номери з переліку; не вигадуй вакансій і не повторюй номерів.
        6. reason — одне коротке речення українською: чим саме вакансія підходить.
        7. Якщо жоден кандидат не підходить — поверни порожній picks.
        8. {{UntrustedPromptText.SystemRule}}
        """;

    private static string BuildRerankUserPrompt(AppliedFilter filter, string userText, IReadOnlyList<VacancyDto> candidates)
    {
        StringBuilder list = new();
        for (int index = 0; index < candidates.Count; index++)
        {
            list.AppendLine(DescribeVacancy(index + 1, candidates[index], includeId: false, RerankDescriptionLength, reason: null));
        }

        StringBuilder builder = new();
        builder.AppendLine($"Повідомлення користувача: {SensitiveTextMasker.Mask(userText)}");
        builder.AppendLine($"Нечіткі побажання: {filter.SoftCriteria ?? "немає"}");
        builder.AppendLine($"Умови: {DescribeFilter(filter)}");
        builder.AppendLine();
        builder.AppendLine($"Кандидати ({candidates.Count}):");
        builder.AppendLine(UntrustedPromptText.Wrap(list.ToString()));
        return builder.ToString();
    }

    /// <summary>Чи може консультант узагалі шукати на сайтах для цього фільтра.</summary>
    private bool CanSearchLive(AppliedFilter filter) =>
        _liveSearch is not null && _options.Value.LiveSearchBelow > 0 && !filter.IsEmpty;

    /// <summary>
    /// Чи шукати на сайтах: консультант під'єднаний до живого пошуку, доречних вакансій у базі менше за поріг
    /// і є що шукати (запит-здогадка, пошуковий рядок чи навички). Відбір повертає щонайбільше
    /// <see cref="ResolveShownCount"/> вакансій, тож поріг не може бути більшим за це число.
    /// </summary>
    private LiveSearchPlan? PlanLiveSearch(AppliedFilter filter, FilterExtractionResult? extraction, int relevantCount)
    {
        int threshold = Math.Min(_options.Value.LiveSearchBelow, ResolveShownCount());
        if (!CanSearchLive(filter) || relevantCount >= threshold)
        {
            return null;
        }

        string? keywords = filter.Queries?.FirstOrDefault()
            ?? filter.Search
            ?? (filter.Skills is { Count: > 0 } skills ? string.Join(' ', skills.Take(2)) : null);
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return null;
        }

        keywords = keywords.Trim();
        if (keywords.Length > MaxLiveKeywordsLength)
        {
            keywords = keywords[..MaxLiveKeywordsLength].TrimEnd();
        }

        bool remoteOnly = filter.WorkFormat is { Count: 1 } formats && formats[0] == "remote";
        int? minSalary = filter.MinSalary is decimal salary ? (int)Math.Min(salary, 100_000m) : null;
        int pages = Math.Clamp(extraction?.Pages ?? 1, 1, MaxLivePages);
        return new LiveSearchPlan(ParseSites(extraction?.Sites), keywords, remoteOnly, minSalary, filter.CitySlug, pages);
    }

    private static List<JobSource> ParseSites(IReadOnlyList<string>? values)
    {
        List<JobSource> sites = [];
        foreach (string? value in values ?? [])
        {
            JobSource? site = value?.Trim().ToLowerInvariant() switch
            {
                "djinni" => JobSource.Djinni,
                "dou" => JobSource.Dou,
                "workua" or "work.ua" => JobSource.WorkUa,
                "robotaua" or "robota.ua" => JobSource.RobotaUa,
                _ => null
            };

            if (site is JobSource source && !sites.Contains(source))
            {
                sites.Add(source);
            }
        }

        return sites.Count > 0 ? sites : [.. DefaultLiveSites];
    }

    private static string DescribeLiveSearchStart(LiveSearchPlan plan) =>
        $"У базі замало підходящих вакансій — шукаю «{plan.Keywords}» на сайтах: "
            + string.Join(", ", plan.Sites.Select(SiteName))
            + "…";

    /// <summary>Назва сайту для користувача.</summary>
    internal static string SiteName(JobSource source) => source switch
    {
        JobSource.Djinni => "Djinni",
        JobSource.Dou => "DOU",
        JobSource.WorkUa => "Work.ua",
        JobSource.RobotaUa => "Robota.ua",
        _ => source.ToString()
    };

    /// <summary>
    /// Наступний стан живого пошуку; збій пошуку не обриває відповідь — консультант працює з тим, що є в базі.
    /// </summary>
    private async Task<LiveSearchProgress?> TryReadNextAsync(IAsyncEnumerator<LiveSearchProgress> progress, CancellationToken ct)
    {
        try
        {
            return await progress.MoveNextAsync() ? progress.Current : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Живий пошук на сайтах для ШІ-консультанта не вдався; відповідаємо за базою");
            return null;
        }
    }

    /// <summary>
    /// Послаблення критеріїв, коли кандидатів немає зовсім (US-005, критерій 3).
    /// </summary>
    private async Task<SearchOutcome> RelaxAsync(AppliedFilter filter, CancellationToken ct)
    {
        List<(string Key, int Count)> probes = [];
        foreach (string key in FilterKeys)
        {
            if (!HasCriteria(filter, key))
            {
                continue;
            }

            // Пробний запит: скільки вакансій дасть зняття саме цього критерію
            int found = (await SearchRelaxedAsync(filter, [key], ct)).Count;
            probes.Add((key, found));
        }

        if (probes.Count == 0)
        {
            return new SearchOutcome(Array.Empty<VacancyDto>(), true, Array.Empty<string>(), null);
        }

        // Спершу знімаємо «умови», потім суть запиту (CoreFilterKeys). У межах групи
        // найбільше «звузив» той критерій, зняття якого відкриває найбільше вакансій;
        // за рівної кількості — порядок ключів у FilterKeys (детермінованість)
        List<string> order = probes
            .OrderBy(probe => CoreFilterKeys.Contains(probe.Key))
            .ThenByDescending(probe => probe.Count)
            .ThenBy(probe => Array.IndexOf(FilterKeys, probe.Key))
            .Select(probe => probe.Key)
            .ToList();

        List<string> relaxed = [];
        IReadOnlyList<VacancyDto> nearest = Array.Empty<VacancyDto>();

        // Знімаємо критерії по одному, доки не з'являться результати (не більше трьох)
        foreach (string key in order.Take(MaxRelaxedKeys))
        {
            relaxed.Add(key);
            List<VacancyDto> relaxedSearch = await SearchRelaxedAsync(filter, relaxed, ct);
            if (relaxedSearch.Count > 0)
            {
                nearest = relaxedSearch.Take(RelaxationVacancyLimit).ToList();
                break;
            }
        }

        if (nearest.Count == 0)
        {
            return new SearchOutcome(Array.Empty<VacancyDto>(), false, relaxed, BuildNoResultsDisclaimer(relaxed));
        }

        return new SearchOutcome(nearest, false, relaxed, BuildDisclaimer(relaxed));
    }

    /// <summary>
    /// Побудувати параметри каталогу з фільтра діалогу, пропускаючи зняті критерії.
    /// </summary>
    /// <summary>
    /// Пошук без знятих критеріїв, але з тими самими словами: модель часто кладе посаду лише в запити-здогадки
    /// (search порожній), і без них «кухар у Вінниці» після зняття міста дав би будь-які вакансії з категорії.
    /// Спершу — за запитами-здогадками: найближчі мають бути саме про те, що людина шукає.
    /// </summary>
    private async Task<List<VacancyDto>> SearchRelaxedAsync(AppliedFilter filter, IReadOnlyCollection<string> relaxed, CancellationToken ct)
    {
        VacancyFilterParameters withoutRelaxed = BuildParameters(filter, RelaxationVacancyLimit, relaxed);
        AppliedFilter remaining = filter.Clone();
        remaining.Search = withoutRelaxed.Search;
        remaining.CategoryGroup = withoutRelaxed.CategoryGroup;
        remaining.WorkFormat = relaxed.Contains("work_format") ? null : filter.WorkFormat;
        remaining.MaxExperienceMonths = withoutRelaxed.MaxExperienceMonths;
        // Зарплату — з фільтра (USD), а не з параметрів каталогу: там межі без валюти (див. BuildParameters)
        remaining.MinSalary = relaxed.Contains("min_salary") ? null : filter.MinSalary;
        remaining.MaxSalary = relaxed.Contains("max_salary") ? null : filter.MaxSalary;
        remaining.Location = withoutRelaxed.Location;
        remaining.Skills = withoutRelaxed.Skills;
        return await CollectCandidatesAsync(remaining, ct, queriesFirst: true);
    }

    private static VacancyFilterParameters BuildParameters(
        AppliedFilter filter,
        int pageSize,
        IReadOnlyCollection<string>? skipped = null)
    {
        HashSet<string> skippedKeys = skipped is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(skipped, StringComparer.Ordinal);

        return new VacancyFilterParameters
        {
            Page = 1,
            PageSize = pageSize,
            OnlyActive = true,
            Search = skippedKeys.Contains("search") ? null : filter.Search,
            CategoryGroup = skippedKeys.Contains("category_group") ? null : filter.CategoryGroup,
            WorkFormat = skippedKeys.Contains("work_format") ? null : ToWorkFormatFlags(filter.WorkFormat),
            MaxExperienceMonths = skippedKeys.Contains("max_experience_months") ? null : filter.MaxExperienceMonths,
            // Каталог порівнює числа без валюти, а фільтр у USD. Тут — лише межі, які не відкинуть жодної вакансії,
            // що підходить у будь-якій валюті; точну перевірку з перерахунком робить FitsSalary
            MinSalary = skippedKeys.Contains("min_salary") || filter.MinSalary is not decimal minUsd
                ? null
                : Math.Floor(minUsd * UahPerUsd / UahPerEur),
            MaxSalary = skippedKeys.Contains("max_salary") || filter.MaxSalary is not decimal maxUsd
                ? null
                : Math.Min(Math.Ceiling(maxUsd * UahPerUsd), MaxSalaryBound),
            Location = skippedKeys.Contains("location") ? null : filter.Location,
            Skills = skippedKeys.Contains("skills") ? null : filter.Skills
        };
    }

    /// <summary>
    /// Перетворити формати роботи з фільтра на прапорці каталогу (об'єднання «будь-який із»).
    /// </summary>
    private static WorkFormat? ToWorkFormatFlags(IReadOnlyList<string>? formats)
    {
        if (formats is null || formats.Count == 0)
        {
            return null;
        }

        WorkFormat flags = WorkFormat.None;
        foreach (string format in formats)
        {
            flags |= format.ToLowerInvariant() switch
            {
                "remote" => WorkFormat.Remote,
                "hybrid" => WorkFormat.Hybrid,
                "office" => WorkFormat.Office,
                _ => WorkFormat.None
            };
        }

        return flags == WorkFormat.None ? null : flags;
    }

    private static bool HasCriteria(AppliedFilter filter, string key) => key switch
    {
        "search" => !string.IsNullOrWhiteSpace(filter.Search),
        "category_group" => !string.IsNullOrWhiteSpace(filter.CategoryGroup),
        "work_format" => filter.WorkFormat is { Count: > 0 },
        "max_experience_months" => filter.MaxExperienceMonths is not null,
        "min_salary" => filter.MinSalary is not null,
        "max_salary" => filter.MaxSalary is not null,
        "location" => !string.IsNullOrWhiteSpace(filter.Location),
        "skills" => filter.Skills is { Count: > 0 },
        _ => false
    };

    /// <summary>
    /// Промпт відповіді: історія діалогу (з замаскованими ПД) + поточний запит + рівно ті вакансії,
    /// які пішли клієнту (FUNC-001).
    /// </summary>
    private static IReadOnlyList<ChatMessage> BuildSummaryPrompt(
        IReadOnlyList<ChatMessageDB> history,
        string userText,
        AppliedFilter filter,
        SearchOutcome outcome)
    {
        List<ChatMessage> messages = [new ChatMessage(ChatRole.System, SummarySystemPrompt)];

        foreach (ChatMessageDB message in history)
        {
            messages.Add(new ChatMessage(
                message.Author == ChatMessageAuthor.User ? ChatRole.User : ChatRole.Assistant,
                SensitiveTextMasker.Mask(message.Content)));
        }

        messages.Add(new ChatMessage(ChatRole.User, BuildSummaryUserPrompt(userText, filter, outcome)));
        return messages;
    }

    private static string BuildSummaryUserPrompt(string userText, AppliedFilter filter, SearchOutcome outcome)
    {
        StringBuilder builder = new();
        builder.AppendLine($"Запит користувача: {SensitiveTextMasker.Mask(userText)}");
        builder.AppendLine($"Застосований фільтр: {DescribeFilter(filter)}");
        if (!string.IsNullOrWhiteSpace(filter.SoftCriteria))
        {
            builder.AppendLine($"Нечіткі побажання: {filter.SoftCriteria}");
        }

        if (!string.IsNullOrWhiteSpace(outcome.Disclaimer))
        {
            builder.AppendLine($"Увага: {outcome.Disclaimer}");
        }

        builder.AppendLine();

        if (!outcome.Searched)
        {
            // Не «нічого не знайдено»: пошуку не було, бо користувач не сказав, що шукає, або репліка не про пошук
            builder.AppendLine(filter.IsEmpty
                ? "Вакансії з каталогу: не шукали — користувач ще не сказав, яку роботу шукає. "
                    + "Відповідай на його репліку коротко й спитай про посаду чи сферу, місто або формат роботи, досвід і зарплату."
                : "Вакансії з каталогу: нового пошуку не було — репліка користувача не просить шукати (подяка, прощання, "
                    + "емоція, питання про тебе чи про вже показані вакансії). Відповідай на неї коротко й по суті; не перелічуй "
                    + "вакансії заново і не кажи, що нічого не знайдено. Про раніше показані вакансії відповідай з історії діалогу.");
            return builder.ToString();
        }

        if (outcome.Vacancies.Count == 0)
        {
            builder.AppendLine("Вакансії з каталогу: 0 (точних збігів немає).");
            return builder.ToString();
        }

        builder.AppendLine($"Вакансії з каталогу ({outcome.Vacancies.Count}):");
        StringBuilder list = new();
        int index = 1;
        foreach (VacancyDto vacancy in outcome.Vacancies)
        {
            string? reason = outcome.Reasons?.GetValueOrDefault(vacancy.Id);
            list.AppendLine(DescribeVacancy(index++, vacancy, includeId: true, PromptDescriptionLength, reason));
        }

        // Тексти вакансій написані на сторонніх сайтах: окремий блок даних, а не частина запиту
        builder.AppendLine(UntrustedPromptText.Wrap(list.ToString()));
        return builder.ToString();
    }

    private static string DescribeVacancy(int index, VacancyDto vacancy, bool includeId, int descriptionLength, string? reason)
    {
        string experience = vacancy.ExperienceMonths is int months
            ? $"{months} міс."
            : UntrustedPromptText.Field(vacancy.Experience, PromptFieldLength, "не вказано");

        string id = includeId ? $"id: {vacancy.Id}; " : string.Empty;
        string why = reason is null ? string.Empty : $"; чому відібрано: {reason}";
        return $"{index}. {id}назва: {UntrustedPromptText.Field(vacancy.Title, PromptFieldLength, "—")}; "
            + $"компанія: {UntrustedPromptText.Field(vacancy.Company, PromptFieldLength, "—")}; "
            + $"зарплата: {DescribeSalary(vacancy)}; локація: {UntrustedPromptText.Field(vacancy.Location, PromptFieldLength, "—")}; "
            + $"формат: {DescribeWorkFormat(vacancy.WorkFormat)}; досвід: {experience}; "
            + $"опис: {UntrustedPromptText.Field(Excerpt(vacancy.Description, descriptionLength), descriptionLength, "—")}{why}";
    }

    /// <summary>
    /// Уривок опису для моделі. Описи часто починаються з довгої реклами компанії, а обов'язки й вимоги
    /// опиняються за межею обрізання; тоді лишаємо коротку чверть вступу й переходимо до змістовної частини.
    /// </summary>
    private static string? Excerpt(string? description, int length)
    {
        if (description is null || description.Length <= length)
        {
            return description;
        }

        int intro = length / 4;
        Match core = DescriptionCoreStart.Match(description);
        int start = core.Success ? core.Groups["h"].Index : -1;
        if (start <= intro)
        {
            return description;
        }

        return description[..intro].TrimEnd() + " … " + description[start..];
    }

    private static string DescribeSalary(VacancyDto vacancy)
    {
        string currency = UntrustedPromptText.Field(vacancy.Currency, 10, "USD");
        string? min = vacancy.SalaryMin?.ToString("0.##", CultureInfo.InvariantCulture);
        string? max = vacancy.SalaryMax?.ToString("0.##", CultureInfo.InvariantCulture);

        return (min, max) switch
        {
            (null, null) => "не вказана",
            (not null, null) => $"від {min} {currency}",
            (null, not null) => $"до {max} {currency}",
            _ when min == max => $"{min} {currency}",
            _ => $"{min}–{max} {currency}"
        };
    }

    private static string DescribeWorkFormat(WorkFormat formats)
    {
        List<string> parts = [];
        if (formats.HasFlag(WorkFormat.Remote))
        {
            parts.Add("віддалено");
        }

        if (formats.HasFlag(WorkFormat.Hybrid))
        {
            parts.Add("гібрид");
        }

        if (formats.HasFlag(WorkFormat.Office))
        {
            parts.Add("офіс");
        }

        return parts.Count == 0 ? "не вказано" : string.Join(", ", parts);
    }

    private static string DescribeFilter(AppliedFilter filter)
    {
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            parts.Add($"пошук «{filter.Search}»");
        }

        if (!string.IsNullOrWhiteSpace(filter.CategoryGroup))
        {
            parts.Add($"категорія {filter.CategoryGroup}");
        }

        if (filter.WorkFormat is { Count: > 0 })
        {
            parts.Add($"формат роботи: {string.Join(", ", filter.WorkFormat)}");
        }

        if (filter.MaxExperienceMonths is int months)
        {
            parts.Add($"досвід до {months} міс.");
        }

        if (filter.MinSalary is not null || filter.MaxSalary is not null)
        {
            string min = filter.MinSalary?.ToString("0.##", CultureInfo.InvariantCulture) ?? "0";
            string max = filter.MaxSalary?.ToString("0.##", CultureInfo.InvariantCulture) ?? "∞";
            parts.Add($"зарплата {min}–{max} USD");
        }

        if (!string.IsNullOrWhiteSpace(filter.Location))
        {
            parts.Add($"локація {filter.Location}");
        }

        if (filter.Skills is { Count: > 0 })
        {
            parts.Add($"навички: {string.Join(", ", filter.Skills)}");
        }

        return parts.Count == 0 ? "без обмежень" : string.Join("; ", parts);
    }

    private static string DescribeFilterKey(string key) => key switch
    {
        "search" => "пошуковий запит",
        "category_group" => "категорія",
        "work_format" => "формат роботи",
        "max_experience_months" => "досвід",
        "min_salary" => "мінімальна зарплата",
        "max_salary" => "максимальна зарплата",
        "location" => "локація",
        "skills" => "навички",
        _ => key
    };

    private static string BuildDisclaimer(IReadOnlyList<string> relaxed)
    {
        string criteria = string.Join(", ", relaxed.Select(DescribeFilterKey));
        return $"Точних збігів не знайдено. Щоб показати результати, знято критерії: {criteria}. "
            + "Наведені вакансії відповідають запиту не на 100%.";
    }

    private static string BuildNoResultsDisclaimer(IReadOnlyList<string> relaxed)
    {
        if (relaxed.Count == 0)
        {
            return "Точних збігів не знайдено, і навіть після послаблення критеріїв вакансій немає. "
                + "Спробуйте змінити або прибрати частину умов.";
        }

        string criteria = string.Join(", ", relaxed.Select(DescribeFilterKey));
        return $"Точних збігів не знайдено, і навіть після зняття критеріїв ({criteria}) вакансій немає. "
            + "Спробуйте інший запит або звичайний пошук за фільтрами.";
    }

    /// <summary>
    /// Системний промпт витягу фільтра: закриті словники (категорії, формати) і семантика кожного поля.
    /// </summary>
    private static string BuildExtractionPrompt(AppliedFilter previousFilter)
    {
        string categories = string.Join(", ", CategoryGroups.All);

        return $"""
            Ти перетворюєш запит користувача на структурований фільтр каталогу вакансій платформи Waterfall.
            Поверни JSON за схемою. Заповнюй лише ті поля, які випливають з нового повідомлення або мають змінити поточний фільтр; решту залишай null.

            Поточний фільтр діалогу (те, що вже обрано раніше; уточнення має його звужувати, а не починати пошук заново):
            {previousFilter.ToJson()}

            Правила значень:
            - category_group: лише одне значення з переліку: {categories}. Якщо запит не про категорію — null.
            - work_format: будь-яка підмножина ["remote","hybrid","office"]; "віддалено" — remote, "гібрид" — hybrid, "в офісі"/"офіс" — office.
            - max_experience_months: скільки місяців досвіду має користувач — вакансії з більшою вимогою йому не підходять ("без досвіду", "можна без досвіду", "студент" — 0; джуніор — близько 12, мідл — близько 36, сеньйор — близько 60).
            - min_salary і max_salary: зарплата в USD на місяць, лише якщо користувач її назвав. Сума без валюти — це гривні («25 тисяч», «50к», «від 30000»): переведи за курсом 41,5 грн за 1 USD (50 000 грн ≈ 1200 USD); 1 EUR ≈ 1,08 USD.
            - location: місто або країна підрядком.
            - skills: окремі конкретні технології чи навички (Python, C#, SQL, Figma), без загальних слів.
            - search: вільний текст лише тоді, коли його не можна виразити іншими полями (наприклад, назва посади).
            - clear: ключі фільтра, які користувач просить прибрати ("зарплата не важлива" — ["min_salary","max_salary"], "будь-який формат" — ["work_format"]).
            - queries: 1–5 коротких пошукових запитів (1–3 слова кожен) — назви посад чи ключові слова, за якими шукати вакансії; першим став найточніший. Для нечітких побажань («багато спілкування з людьми», «щось творче») запропонуй посади, що їм відповідають («менеджер з продажу», «рекрутер», «customer support»). Можна змішувати українські й англійські назви. Якщо суть пошуку не змінилася — null.
            - soft_criteria: нечіткі побажання, які не виразити іншими полями («багато спілкування з людьми», «без нічних змін»), одним рядком; інакше null. Лише до поточної посади чи сфери: якщо користувач перейшов на іншу посаду, не переносити побажання до попередньої — поверни тільки нові або додай "soft_criteria" у clear.
            - city_slug: якщо назване місто — його назва латиницею в нижньому регістрі, як в адресах сайтів (kyiv, lviv, odesa, kharkiv, dnipro); інакше null.
            - sites: де шукати, якщо в базі буде мало вакансій: підмножина ["djinni","dou","workua","robotaua"]. Djinni і DOU — переважно IT; Work.ua і Robota.ua — усі сфери. Якщо не впевнений — null.
            - pages: 1 або 2 — скільки сторінок кожного сайту читати (2 — лише для дуже широкого запиту); інакше null.
            - intent: "search", якщо користувач щось шукає, уточнює чи змінює пошук, навіть нечітко («щось творче», «а від 20 тисяч?», «покажи ще»); "chat", якщо репліка не просить шукати: привітання, подяка, прощання, емоція чи оцінка («ти дурак?»), питання про тебе чи про вже показані вакансії («а яка з них краща?»).
            Не вигадуй значень умов (формат, досвід, зарплата, місто), про які користувач не говорив.
            """;
    }

    private int ResolveHistoryLimit() => Math.Clamp(_options.Value.HistoryMessages, 1, 50);

    /// <summary>
    /// Результат пошуку з можливим послабленням критеріїв.
    /// </summary>
    /// <param name="Vacancies">Вакансії, які буде показано.</param>
    /// <param name="Exact">false — застосовано послаблення або жодна не відповідає побажанням повністю.</param>
    /// <param name="Relaxed">Зняті критерії фільтра.</param>
    /// <param name="Disclaimer">Пояснення для користувача, коли результат неточний.</param>
    /// <param name="Reasons">Чому модель відібрала вакансію (за id); лише після відбору.</param>
    /// <param name="RelevantCount">
    /// Скільки показаних справді доречні, якщо не всі: без відбору моделлю — лише збіги за назвою.
    /// null — усі показані (точний результат).
    /// </param>
    /// <param name="Searched">false — пошуку не було: немає критеріїв або репліка не про пошук (див. IsChatOnly).</param>
    private sealed record SearchOutcome(
        IReadOnlyList<VacancyDto> Vacancies,
        bool Exact,
        IReadOnlyList<string> Relaxed,
        string? Disclaimer,
        IReadOnlyDictionary<Guid, string>? Reasons = null,
        int? RelevantCount = null,
        bool Searched = true)
    {
        /// <summary>Репліка без пошуку: вакансій немає, але це не «нічого не знайдено».</summary>
        public static SearchOutcome NotSearched { get; } =
            new(Array.Empty<VacancyDto>(), true, Array.Empty<string>(), null, Searched: false);
    }
}
