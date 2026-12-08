// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Waterfall.Client.Interfaces;
using Waterfall.Client.Models.Ai;
using Waterfall.Client.Models.Vacancies;
using Waterfall.Repository.Entities;
using Waterfall.Repository.Helpers;

namespace Waterfall.Client.Services;

/// <summary>
/// Прямий OpenAI-сумісний клієнт ШІ-консультанта (<c>POST {BaseUrl}/chat/completions</c>, <c>stream: true</c>)
/// для роботи в офлайн-режимі без Waterfall API сервера (OpenRouter, OpenAI, Gemini, Groq, Ollama тощо).
/// Використовує статичний системний префікс і append-only історію з tool calling (<c>search_vacancies</c>),
/// щоб максимально зберігати KV prefix cache та уникати втрати контексту на уточнювальних репліках.
/// </summary>
public sealed class DirectOpenAiConsultantService : IOfflineAiConsultantService
{
    private const string SearchToolName = "search_vacancies";
    private const int MaxHistoryMessages = 24;
    private const int TrimChunkSize = 8;
    private const int DefaultSearchLimit = 6;
    private const int MaxSearchLimit = 10;
    private const int MaxToolRounds = 2;
    private const int MaxStreamChars = 32_000;
    private const int MaxStoredAssistantChars = 4_000;
    private const string DefaultReasoningEffort = "low";

    /// <summary>Скільки символів коротких текстових полів вакансії (назва, компанія, локація, досвід) бачить модель.</summary>
    private const int PromptFieldLength = 150;

    /// <summary>Скільки символів опису вакансії бачить модель під час аналізу.</summary>
    private const int AnalysisDescriptionLength = 1200;

    private const string ChatSystemPrompt =
        $$"""
        Ти — кар'єрний ШІ-консультант платформи пошуку роботи Waterfall (працюєш у локальному офлайн-режимі).
        Відповідай українською мовою, структуровано й по суті.

        Правила роботи з інструментом search_vacancies:
        1. Коли користувач шукає вакансії, додає або змінює критерії (технології, зарплату, досвід, місто, формат роботи) — виклич search_vacancies.
        2. Коли користувач ставить уточнювальне запитання щодо вже знайдених у цьому діалозі вакансій («яка з них краща?», «порівняй», «що підтягнути для першої?») — НЕ викликай search_vacancies повторно, відповідай на основі вже отриманих результатів у історії.
        3. Використовуй ЛИШЕ реальні вакансії, повернуті search_vacancies. Ніколи не вигадуй вакансії, компанії чи зарплати.
        4. Якщо search_vacancies повернув наближені результати зі знятими фільтрами — коротко згадай про це.
        5. Не виводь персональні дані користувача та внутрішні ідентифікатори.
        6. {{UntrustedPromptText.SystemRule}}
        """;

    private const string AnalysisSystemPrompt =
        "Ти — кар'єрний ШІ-консультант Waterfall. Відповідай українською, стисло й структуровано: розбери вимоги, сильні сторони, можливі ризики та що варто підтягнути кандидату. Якщо вакансій кілька — порівняй їх. Використовуй заголовки (###) і марковані списки замість Markdown-таблиць (|...|). "
        + UntrustedPromptText.SystemRule;

    private static readonly ClientJsonContext Json = ClientJsonContext.Default;

    private static readonly IReadOnlyList<OpenAiToolDefinition> SearchTools =
    [
        new OpenAiToolDefinition
        {
            Type = "function",
            Function = new OpenAiToolFunction
            {
                Name = SearchToolName,
                Description = "Пошук вакансій у локальній базі користувача за критеріями. Викликай для нових пошуків або зміни фільтрів; не викликай для питань про вже знайдені вакансії.",
                Parameters = JsonDocument.Parse(
                    """
                    {
                      "type": "object",
                      "properties": {
                        "search": { "type": "string", "description": "Вільний текстовий пошук за назвою або описом ролі (напр. 'Backend', 'QA Automation')." },
                        "skills": { "type": "array", "items": { "type": "string" }, "description": "Ключові технології або навички (напр. ['Python', 'Django'] або ['C#', '.NET'])." },
                        "work_format": { "type": "string", "enum": ["remote", "hybrid", "office"], "description": "Формат роботи: remote (віддалено), hybrid (гібрид), office (офіс)." },
                        "min_salary": { "type": "number", "description": "Мінімальна зарплата у вказаній валюті (за замовчуванням USD; якщо користувач назвав суму в грн/EUR — передай її як є і вкажи salary_currency)." },
                        "max_salary": { "type": "number", "description": "Максимальна зарплата у вказаній валюті (за замовчуванням USD)." },
                        "salary_currency": { "type": "string", "enum": ["USD", "UAH", "EUR"], "description": "Валюта для min_salary/max_salary (за замовчуванням USD)." },
                        "max_experience_months": { "type": "integer", "description": "Максимальний досвід у місяцях (без досвіду = 0, junior = 12, до 2 років = 24)." },
                        "location": { "type": "string", "description": "Місто або країна у називному відмінку (напр. 'Київ', 'Львів')." },
                        "limit": { "type": "integer", "description": "Кількість вакансій (1-10, за замовчуванням 6)." }
                      }
                    }
                    """).RootElement.Clone()
            }
        }
    ];

    private readonly HttpClient _http;
    private readonly ILocalAiConfigStore _config;
    private readonly ILocalVacancyStore? _localVacancies;
    private readonly List<OpenAiChatMessage> _history = [];
    private bool _toolsSupported = true;
    private bool _reasoningEffortSupported = true;
    private string? _lastConfigFingerprint;

    public DirectOpenAiConsultantService(
        HttpClient http,
        ILocalAiConfigStore config,
        ILocalVacancyStore? localVacancies = null)
    {
        _http = http;
        _config = config;
        _localVacancies = localVacancies;
    }

    public void ResetConversation() => _history.Clear();

    public async IAsyncEnumerable<AiStreamEvent> SendMessageAsync(
        string text,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await _config.EnsureLoadedAsync(ct);
        string? apiKey = await _config.GetApiKeyAsync(ct);
        EnsureReady(apiKey);
        ResetProviderCapabilitiesIfConfigChanged();

        // THR-06: маскуємо email та номери телефонів перед відправленням зовнішньому LLM.
        string maskedText = SensitiveTextMasker.Mask(text);

        bool canUseTools = _toolsSupported && _localVacancies is not null;
        if (!canUseTools)
        {
            await foreach (AiStreamEvent fallbackEvent in SendWithoutToolsAsync(maskedText, apiKey, ct).ConfigureAwait(false))
            {
                yield return fallbackEvent;
            }

            yield break;
        }

        List<OpenAiChatMessage> pendingTurn = [new OpenAiChatMessage { Role = "user", Content = maskedText }];
        bool fellBackToPlainChat = false;

        for (int round = 0; round <= MaxToolRounds; round++)
        {
            List<OpenAiChatMessage> messages = BuildChatMessages(pendingTurn);
            StreamPassResult pass = new();
            IReadOnlyList<OpenAiToolDefinition>? toolsForRound = round < MaxToolRounds ? SearchTools : null;

            bool retryWithoutTools = false;
            await using IAsyncEnumerator<AiStreamEvent> enumerator =
                StreamSinglePassAsync(messages, apiKey, toolsForRound, pass, ct).GetAsyncEnumerator(ct);

            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (ToolCallingNotSupportedException) when (round == 0 && pendingTurn.Count == 1)
                {
                    _toolsSupported = false;
                    retryWithoutTools = true;
                    break;
                }

                if (!hasNext)
                {
                    break;
                }

                yield return enumerator.Current;
            }

            if (retryWithoutTools)
            {
                fellBackToPlainChat = true;
                break;
            }

            if (pass.ToolCalls.Count > 0 && round < MaxToolRounds)
            {
                pendingTurn.Add(new OpenAiChatMessage
                {
                    Role = "assistant",
                    Content = pass.Text.Length > 0 ? pass.Text.ToString() : null,
                    ToolCalls = pass.ToolCalls
                });

                foreach (OpenAiToolCall call in pass.ToolCalls)
                {
                    (string toolOutput, AiVacanciesEvent? vacanciesEvent) = await ExecuteToolCallAsync(call, ct).ConfigureAwait(false);
                    if (vacanciesEvent is not null && vacanciesEvent.Items.Count > 0)
                    {
                        yield return vacanciesEvent;
                    }

                    pendingTurn.Add(new OpenAiChatMessage
                    {
                        Role = "tool",
                        ToolCallId = call.Id,
                        Name = call.Function.Name,
                        Content = toolOutput
                    });
                }

                continue;
            }

            string? cutoffNote = FormatFinishReasonNote(pass.FinishReason);
            if (cutoffNote is not null)
            {
                yield return new AiDeltaEvent { Text = cutoffNote };
                pass.Text.Append(cutoffNote);
            }

            if (pass.Text.Length > 0)
            {
                pendingTurn.Add(new OpenAiChatMessage { Role = "assistant", Content = ClampForHistory(pass.Text.ToString()) });
                CommitTurnToHistory(pendingTurn);
            }

            yield return new AiDoneEvent();
            yield break;
        }

        if (fellBackToPlainChat)
        {
            await foreach (AiStreamEvent fallbackEvent in SendWithoutToolsAsync(maskedText, apiKey, ct).ConfigureAwait(false))
            {
                yield return fallbackEvent;
            }
        }
    }

    public async IAsyncEnumerable<AiStreamEvent> AnalyzeVacanciesAsync(
        IReadOnlyList<VacancyDto> vacancies,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await _config.EnsureLoadedAsync(ct);
        string? apiKey = await _config.GetApiKeyAsync(ct);
        EnsureReady(apiKey);
        ResetProviderCapabilitiesIfConfigChanged();

        List<OpenAiChatMessage> messages =
        [
            new OpenAiChatMessage { Role = "system", Content = AnalysisSystemPrompt },
            new OpenAiChatMessage { Role = "user", Content = BuildAnalysisPrompt(vacancies) }
        ];

        StreamPassResult pass = new();
        await foreach (AiStreamEvent streamEvent in StreamSinglePassAsync(messages, apiKey, tools: null, pass, ct).ConfigureAwait(false))
        {
            yield return streamEvent;
        }

        string? cutoffNote = FormatFinishReasonNote(pass.FinishReason);
        if (cutoffNote is not null)
        {
            yield return new AiDeltaEvent { Text = cutoffNote };
        }

        yield return new AiDoneEvent();
    }

    private async IAsyncEnumerable<AiStreamEvent> SendWithoutToolsAsync(
        string text,
        string? apiKey,
        [EnumeratorCancellation] CancellationToken ct)
    {
        string userPayload = text;
        if (_history.Count == 0 && _localVacancies is not null)
        {
            SearchExecutionResult fallbackSearch = await RunLocalSearchAsync(new SearchVacanciesToolArgs { Search = text }, ct).ConfigureAwait(false);
            if (fallbackSearch.Matches.Count > 0)
            {
                yield return new AiVacanciesEvent { Items = fallbackSearch.Matches, Exact = true };
                userPayload = $"{text}\n\nРелевантні вакансії з локальної бази:\n{FormatVacancyListForTool(fallbackSearch.Matches)}";
            }
        }

        List<OpenAiChatMessage> pendingTurn = [new OpenAiChatMessage { Role = "user", Content = userPayload }];
        List<OpenAiChatMessage> messages = BuildChatMessages(pendingTurn);
        StreamPassResult pass = new();

        await foreach (AiStreamEvent streamEvent in StreamSinglePassAsync(messages, apiKey, tools: null, pass, ct).ConfigureAwait(false))
        {
            yield return streamEvent;
        }

        string? cutoffNote = FormatFinishReasonNote(pass.FinishReason);
        if (cutoffNote is not null)
        {
            yield return new AiDeltaEvent { Text = cutoffNote };
            pass.Text.Append(cutoffNote);
        }

        if (pass.Text.Length > 0)
        {
            pendingTurn.Add(new OpenAiChatMessage { Role = "assistant", Content = ClampForHistory(pass.Text.ToString()) });
            CommitTurnToHistory(pendingTurn);
        }

        yield return new AiDoneEvent();
    }

    private List<OpenAiChatMessage> BuildChatMessages(List<OpenAiChatMessage> pendingTurn)
    {
        List<OpenAiChatMessage> messages = new(1 + _history.Count + pendingTurn.Count)
        {
            new OpenAiChatMessage { Role = "system", Content = ChatSystemPrompt }
        };
        messages.AddRange(_history);
        messages.AddRange(pendingTurn);
        return messages;
    }

    private void CommitTurnToHistory(IReadOnlyList<OpenAiChatMessage> turnMessages)
    {
        _history.AddRange(turnMessages);
        if (_history.Count <= MaxHistoryMessages)
        {
            return;
        }

        // Обрізаємо блоками по межі user-повідомлення, щоб не залишати осиротілих tool-відповідей
        // і не зсувати префікс кешу на кожному ході.
        int cut = Math.Min(TrimChunkSize, _history.Count - 2);
        while (cut < _history.Count - 1 && !string.Equals(_history[cut].Role, "user", StringComparison.Ordinal))
        {
            cut++;
        }

        if (cut > 0 && cut < _history.Count)
        {
            _history.RemoveRange(0, cut);
        }
    }

    private void ResetProviderCapabilitiesIfConfigChanged()
    {
        string fingerprint = $"{_config.BaseUrl.AbsoluteUri}|{_config.Model}";
        if (!string.Equals(_lastConfigFingerprint, fingerprint, StringComparison.Ordinal))
        {
            _lastConfigFingerprint = fingerprint;
            _toolsSupported = true;
            _reasoningEffortSupported = true;
        }
    }

    private void EnsureReady(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(_config.Model))
        {
            throw new AiConsultantException(
                null,
                null,
                "Для ШІ в офлайн-режимі вкажіть модель та API-ключ у Налаштуваннях.",
                AiConsultantException.LlmUnavailableCode);
        }

        if (string.IsNullOrWhiteSpace(apiKey) && !ApiEndpointUrl.IsAndroidCleartextAllowedHost(_config.BaseUrl.Host))
        {
            throw new AiConsultantException(
                HttpStatusCode.Unauthorized,
                null,
                "Для ШІ в офлайн-режимі вкажіть API-ключ у Налаштуваннях.",
                "UNAUTHORIZED");
        }
    }

    private async IAsyncEnumerable<AiStreamEvent> StreamSinglePassAsync(
        IReadOnlyList<OpenAiChatMessage> messages,
        string? apiKey,
        IReadOnlyList<OpenAiToolDefinition>? tools,
        StreamPassResult result,
        [EnumeratorCancellation] CancellationToken ct)
    {
        Uri endpoint = new(_config.BaseUrl, "chat/completions");
        HttpResponseMessage response;
        while (true)
        {
            OpenAiChatRequest payload = new()
            {
                Model = _config.Model,
                Messages = messages,
                Stream = true,
                ReasoningEffort = _reasoningEffortSupported ? DefaultReasoningEffort : null,
                Tools = tools,
                ToolChoice = tools is not null ? "auto" : null
            };

            using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(payload, Json.OpenAiChatRequest)
            };
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new AiConsultantException(
                    null,
                    null,
                    "Не вдалося з'єднатися з провайдером ШІ. Перевірте Base URL і мережу в Налаштуваннях.",
                    AiConsultantException.LlmUnavailableCode,
                    ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new AiConsultantException(
                    null,
                    null,
                    "Провайдер ШІ не відповів вчасно.",
                    AiConsultantException.LlmUnavailableCode,
                    ex);
            }

            if (response.IsSuccessStatusCode)
            {
                break;
            }

            string? providerMsg = await TryReadProviderErrorAsync(response, ct).ConfigureAwait(false);
            HttpStatusCode failedStatus = response.StatusCode;
            response.Dispose();

            if (_reasoningEffortSupported &&
                failedStatus == HttpStatusCode.BadRequest &&
                providerMsg is not null &&
                providerMsg.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
            {
                _reasoningEffortSupported = false;
                continue;
            }

            if (tools is not null &&
                failedStatus == HttpStatusCode.BadRequest &&
                providerMsg is not null &&
                (providerMsg.Contains("tool", StringComparison.OrdinalIgnoreCase) ||
                 providerMsg.Contains("function", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ToolCallingNotSupportedException(providerMsg);
            }

            throw BuildProviderException(failedStatus, providerMsg);
        }

        using (response)
        {
            Dictionary<int, ToolCallAccumulator> toolAccumulators = [];
            using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            SseParser<string> parser = SseParser.Create(stream);

            await foreach (SseItem<string> item in parser.EnumerateAsync(ct).ConfigureAwait(false))
            {
                string data = item.Data.Trim();
                if (string.IsNullOrEmpty(data))
                {
                    continue;
                }

                if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
                {
                    break;
                }

                OpenAiStreamChunk? chunk;
                try
                {
                    chunk = JsonSerializer.Deserialize(data, Json.OpenAiStreamChunk);
                }
                catch (JsonException)
                {
                    continue;
                }

                OpenAiStreamChoice? choice = chunk?.Choices is { Count: > 0 } choices ? choices[0] : null;
                if (choice is null)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(choice.FinishReason))
                {
                    result.FinishReason = choice.FinishReason;
                }

                if (choice.Delta?.ToolCalls is { Count: > 0 } toolDeltas)
                {
                    foreach (OpenAiStreamToolCallDelta delta in toolDeltas)
                    {
                        if (!toolAccumulators.TryGetValue(delta.Index, out ToolCallAccumulator? acc))
                        {
                            acc = new ToolCallAccumulator(delta.Index);
                            toolAccumulators[delta.Index] = acc;
                        }

                        if (!string.IsNullOrWhiteSpace(delta.Id)) acc.Id = delta.Id;
                        if (!string.IsNullOrWhiteSpace(delta.Function?.Name)) acc.Name = delta.Function.Name;
                        if (!string.IsNullOrEmpty(delta.Function?.Arguments)) acc.Arguments.Append(delta.Function.Arguments);
                    }
                }

                string? content = choice.Delta?.Content;
                if (!string.IsNullOrEmpty(content))
                {
                    result.Text.Append(content);
                    yield return new AiDeltaEvent { Text = content };
                    if (result.Text.Length >= MaxStreamChars)
                    {
                        result.FinishReason = "length";
                        break;
                    }
                }
            }

            foreach (ToolCallAccumulator acc in toolAccumulators.Values.OrderBy(a => a.Index))
            {
                if (!string.IsNullOrWhiteSpace(acc.Name))
                {
                    result.ToolCalls.Add(new OpenAiToolCall
                    {
                        Id = string.IsNullOrWhiteSpace(acc.Id) ? $"call_{acc.Index}" : acc.Id,
                        Type = "function",
                        Function = new OpenAiToolCallFunction
                        {
                            Name = acc.Name,
                            Arguments = acc.Arguments.Length == 0 ? "{}" : acc.Arguments.ToString()
                        }
                    });
                }
            }
        }
    }

    private async Task<(string ToolOutput, AiVacanciesEvent? VacanciesEvent)> ExecuteToolCallAsync(
        OpenAiToolCall call,
        CancellationToken ct)
    {
        if (!string.Equals(call.Function.Name, SearchToolName, StringComparison.OrdinalIgnoreCase))
        {
            return ($"Невідомий інструмент «{call.Function.Name}».", null);
        }

        SearchVacanciesToolArgs args;
        try
        {
            args = JsonSerializer.Deserialize(call.Function.Arguments, Json.SearchVacanciesToolArgs)
                ?? new SearchVacanciesToolArgs();
        }
        catch (JsonException)
        {
            args = new SearchVacanciesToolArgs();
        }

        SearchExecutionResult searchResult = await RunLocalSearchAsync(args, ct).ConfigureAwait(false);
        if (searchResult.Matches.Count == 0)
        {
            return ("У локальній базі не знайдено вакансій за цими критеріями.", null);
        }

        AiVacanciesEvent vacanciesEvent = new()
        {
            Items = searchResult.Matches,
            Exact = searchResult.Exact,
            Relaxed = searchResult.Relaxed,
            Disclaimer = searchResult.Exact
                ? null
                : "Точних збігів у локальній базі не знайдено — показано найближчі варіанти зі зняттям частини обмежень."
        };

        StringBuilder sb = new();
        if (!searchResult.Exact && searchResult.Relaxed.Count > 0)
        {
            sb.Append("Увага: точних збігів немає; знято фільтри: ")
                .Append(string.Join(", ", searchResult.Relaxed))
                .AppendLine(".");
        }

        string? requestedCurrency = string.IsNullOrWhiteSpace(args.SalaryCurrency)
            ? null
            : NormalizeSalaryCurrency(args.SalaryCurrency);

        sb.AppendLine($"Знайдено вакансій ({searchResult.Matches.Count}):");
        sb.Append(FormatVacancyListForTool(searchResult.Matches, requestedCurrency));
        return (sb.ToString(), vacanciesEvent);
    }

    private async Task<SearchExecutionResult> RunLocalSearchAsync(SearchVacanciesToolArgs args, CancellationToken ct)
    {
        if (_localVacancies is null)
        {
            return new SearchExecutionResult([], Exact: true, []);
        }

        IReadOnlyList<VacancyDto> all;
        try
        {
            all = await _localVacancies.GetAllAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return new SearchExecutionResult([], Exact: true, []);
        }

        if (all.Count == 0)
        {
            return new SearchExecutionResult([], Exact: true, []);
        }

        int limit = Math.Clamp(args.Limit ?? DefaultSearchLimit, 1, MaxSearchLimit);
        WorkFormat? workFormat = ParseWorkFormat(args.WorkFormat);
        decimal? minSalary = args.MinSalary is > 0 ? args.MinSalary : null;
        decimal? maxSalary = args.MaxSalary is > 0 ? args.MaxSalary : null;
        string salaryCurrency = NormalizeSalaryCurrency(args.SalaryCurrency);
        int? maxExp = args.MaxExperienceMonths is >= 0 ? args.MaxExperienceMonths : null;
        string? location = string.IsNullOrWhiteSpace(args.Location) ? null : args.Location.Trim();
        string? search = string.IsNullOrWhiteSpace(args.Search) ? null : args.Search.Trim();
        List<string> skills = args.Skills?
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

        List<VacancyDto> exact = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
        if (exact.Count > 0)
        {
            return new SearchExecutionResult(exact, Exact: true, []);
        }

        // Послаблюємо вторинні критерії по черзі (US-005 AC-3), зберігаючи суть запиту (skills/search).
        List<string> relaxed = [];
        if (minSalary is not null)
        {
            minSalary = null;
            relaxed.Add("min_salary");
            List<VacancyDto> attempt = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
            if (attempt.Count > 0) return new SearchExecutionResult(attempt, Exact: false, relaxed);
        }

        if (maxSalary is not null)
        {
            maxSalary = null;
            relaxed.Add("max_salary");
            List<VacancyDto> attempt = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
            if (attempt.Count > 0) return new SearchExecutionResult(attempt, Exact: false, relaxed);
        }

        if (maxExp is not null)
        {
            maxExp = null;
            relaxed.Add("max_experience_months");
            List<VacancyDto> attempt = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
            if (attempt.Count > 0) return new SearchExecutionResult(attempt, Exact: false, relaxed);
        }

        if (workFormat is not null)
        {
            workFormat = null;
            relaxed.Add("work_format");
            List<VacancyDto> attempt = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
            if (attempt.Count > 0) return new SearchExecutionResult(attempt, Exact: false, relaxed);
        }

        if (location is not null)
        {
            location = null;
            relaxed.Add("location");
            List<VacancyDto> attempt = FilterAndRank(all, search, skills, workFormat, minSalary, maxSalary, salaryCurrency, maxExp, location, limit);
            if (attempt.Count > 0) return new SearchExecutionResult(attempt, Exact: false, relaxed);
        }

        return new SearchExecutionResult([], Exact: true, []);
    }

    private static List<VacancyDto> FilterAndRank(
        IReadOnlyList<VacancyDto> all,
        string? search,
        List<string> skills,
        WorkFormat? workFormat,
        decimal? minSalary,
        decimal? maxSalary,
        string salaryCurrency,
        int? maxExperienceMonths,
        string? location,
        int limit)
    {
        List<(VacancyDto Vacancy, int Score)> matches = [];
        string[] searchWords = string.IsNullOrWhiteSpace(search)
            ? []
            : search.Split([' ', ',', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (VacancyDto v in all)
        {
            if (workFormat is { } wf && v.WorkFormat != wf)
            {
                continue;
            }

            if (minSalary is { } minSal)
            {
                decimal converted = VacancyFilterEngine.ConvertSalary(v, salaryCurrency);
                if (converted <= 0m || converted < minSal)
                {
                    continue;
                }
            }

            if (maxSalary is { } maxSal)
            {
                decimal converted = VacancyFilterEngine.ConvertSalary(v, salaryCurrency);
                if (converted <= 0m || converted > maxSal)
                {
                    continue;
                }
            }

            if (maxExperienceMonths is { } maxExp)
            {
                if (v.ExperienceMonths is not int expMonths || expMonths > maxExp)
                {
                    continue;
                }
            }

            if (!string.IsNullOrWhiteSpace(location) &&
                !MatchesLocation(v, location))
            {
                continue;
            }

            int score = 0;
            if (skills.Count > 0)
            {
                int matchedSkills = skills.Count(skill => VacancyFilterEngine.ContainsWord(v, skill, titleOnly: false, includeLocationFields: false));
                if (matchedSkills == 0)
                {
                    continue;
                }

                score += matchedSkills * 4;
            }

            if (searchWords.Length > 0)
            {
                int matchedWords = searchWords.Count(word => VacancyFilterEngine.ContainsWord(v, word, titleOnly: false, includeLocationFields: true));
                if (matchedWords == 0 && skills.Count == 0)
                {
                    continue;
                }

                score += matchedWords * 2;
            }

            if (v.SalaryMin.HasValue || v.SalaryMax.HasValue)
            {
                score += 1;
            }

            matches.Add((v, score));
        }

        return matches
            .OrderByDescending(m => m.Score)
            .ThenByDescending(m => m.Vacancy.PublishedAt)
            .Take(limit)
            .Select(m => m.Vacancy)
            .ToList();
    }

    private static bool MatchesLocation(VacancyDto v, string location)
    {
        if (!string.IsNullOrWhiteSpace(v.Location) && v.Location.Contains(location, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(v.FullAddress) && v.FullAddress.Contains(location, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static WorkFormat? ParseWorkFormat(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "remote" => WorkFormat.Remote,
        "hybrid" => WorkFormat.Hybrid,
        "office" => WorkFormat.Office,
        _ => null
    };

    private static string NormalizeSalaryCurrency(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "UAH" or "ГРН" or "₴" => "UAH",
        "EUR" or "€" => "EUR",
        _ => "USD"
    };

    private static string ClampForHistory(string text) =>
        text.Length <= MaxStoredAssistantChars ? text : text[..MaxStoredAssistantChars] + "…";

    /// <summary>Перелік вакансій для моделі: окремий блок даних, бо тексти вакансій написані на сторонніх сайтах.</summary>
    private static string FormatVacancyListForTool(IReadOnlyList<VacancyDto> vacancies, string? requestedCurrency = null)
    {
        StringBuilder sb = new();
        for (int i = 0; i < vacancies.Count; i++)
        {
            sb.Append(i + 1).Append(". ").AppendLine(FormatVacancySummary(vacancies[i], requestedCurrency));
        }

        return UntrustedPromptText.Wrap(sb.ToString());
    }

    private static string BuildAnalysisPrompt(IReadOnlyList<VacancyDto> vacancies)
    {
        StringBuilder sb = new();
        sb.AppendLine(vacancies.Count == 1
            ? "Проаналізуй цю вакансію:"
            : $"Проаналізуй і порівняй ці {vacancies.Count} вакансії:");

        StringBuilder data = new();
        for (int i = 0; i < vacancies.Count; i++)
        {
            VacancyDto v = vacancies[i];
            if (i > 0)
            {
                data.AppendLine();
            }

            data.Append($"{i + 1}. ").AppendLine(FormatVacancySummary(v));
            if (!string.IsNullOrWhiteSpace(v.Description))
            {
                data.AppendLine("Опис: " + UntrustedPromptText.Field(v.Description, AnalysisDescriptionLength));
            }
        }

        sb.AppendLine(UntrustedPromptText.Wrap(data.ToString()));
        return sb.ToString();
    }

    private static string FormatVacancySummary(VacancyDto v, string? requestedCurrency = null)
    {
        // Кожне текстове поле зібрано зі стороннього сайту: очищуємо перед тим, як віддати моделі
        List<string> parts = [UntrustedPromptText.Field(v.Title, PromptFieldLength, "—")];
        if (!string.IsNullOrWhiteSpace(v.Company)) parts.Add($"компанія: {UntrustedPromptText.Field(v.Company, PromptFieldLength)}");
        if (!string.IsNullOrWhiteSpace(v.Location)) parts.Add($"локація: {UntrustedPromptText.Field(v.Location, PromptFieldLength)}");
        if (v.WorkFormat != WorkFormat.None) parts.Add($"формат: {v.WorkFormat}");
        string? salary = FormatSalary(v, requestedCurrency);
        if (salary is not null) parts.Add($"зарплата: {salary}");
        if (!string.IsNullOrWhiteSpace(v.Experience)) parts.Add($"досвід: {UntrustedPromptText.Field(v.Experience, PromptFieldLength)}");
        else if (v.ExperienceMonths is int months) parts.Add($"досвід: {months} міс.");
        if (v.Skills is { Count: > 0 }) parts.Add($"навички: {UntrustedPromptText.Field(string.Join(", ", v.Skills.Take(8)), PromptFieldLength * 2)}");
        return string.Join(" | ", parts);
    }

    private static string? FormatSalary(VacancyDto v, string? requestedCurrency = null)
    {
        string currency = string.IsNullOrWhiteSpace(v.Currency) ? string.Empty : $" {UntrustedPromptText.Field(v.Currency, 10)}";
        string? raw = (v.SalaryMin, v.SalaryMax) switch
        {
            ({ } min, { } max) when min == max => $"{min:0}{currency}",
            ({ } min, { } max) => $"{min:0}–{max:0}{currency}",
            ({ } min, null) => $"від {min:0}{currency}",
            (null, { } max) => $"до {max:0}{currency}",
            _ => null
        };

        if (raw is null || string.IsNullOrWhiteSpace(requestedCurrency))
        {
            return raw;
        }

        string nativeCurrency = NormalizeSalaryCurrency(v.Currency);
        if (string.Equals(nativeCurrency, requestedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        decimal? convMin = v.SalaryMin is { } sMin ? Math.Round(VacancyFilterEngine.ConvertAmount(sMin, v.Currency, requestedCurrency)) : null;
        decimal? convMax = v.SalaryMax is { } sMax ? Math.Round(VacancyFilterEngine.ConvertAmount(sMax, v.Currency, requestedCurrency)) : null;
        string? converted = (convMin, convMax) switch
        {
            ({ } min, { } max) when min == max => $"~{min:0} {requestedCurrency}",
            ({ } min, { } max) => $"~{min:0}–{max:0} {requestedCurrency}",
            ({ } min, null) => $"~від {min:0} {requestedCurrency}",
            (null, { } max) => $"~до {max:0} {requestedCurrency}",
            _ => null
        };

        return converted is null ? raw : $"{raw} ({converted})";
    }

    private static string? FormatFinishReasonNote(string? finishReason) => finishReason?.Trim().ToLowerInvariant() switch
    {
        "length" => "\n\n*(Відповідь обрізано через ліміт довжини моделі.)*",
        "content_filter" or "safety" or "recitation" => "\n\n*(Відповідь зупинено фільтром безпеки провайдера ШІ.)*",
        _ => null
    };

    private static async Task<string?> TryReadProviderErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            OpenAiErrorEnvelope? envelope = await response.Content.ReadFromJsonAsync(Json.OpenAiErrorEnvelope, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(envelope?.Error?.Message) ? null : envelope.Error.Message.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static AiConsultantException BuildProviderException(HttpStatusCode status, string? providerMessage) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new AiConsultantException(
            status,
            null,
            "Невірний API-ключ або недостатньо прав у провайдера ШІ. Перевірте ключ у Налаштуваннях.",
            "UNAUTHORIZED"),
        HttpStatusCode.NotFound => new AiConsultantException(
            status,
            null,
            "Модель або URL провайдера ШІ не знайдено (404). Перевірте адресу та назву моделі в Налаштуваннях.",
            "NOT_FOUND"),
        HttpStatusCode.TooManyRequests => new AiConsultantException(
            status,
            null,
            "Перевищено ліміт запитів у провайдера ШІ. Спробуйте пізніше.",
            AiConsultantException.RateLimitedCode),
        _ => new AiConsultantException(
            status,
            null,
            providerMessage is not null
                ? $"Провайдер ШІ повернув помилку {(int)status}: {providerMessage}"
                : $"Провайдер ШІ повернув помилку {(int)status}.",
            AiConsultantException.LlmUnavailableCode)
    };

    private sealed record SearchExecutionResult(
        IReadOnlyList<VacancyDto> Matches,
        bool Exact,
        IReadOnlyList<string> Relaxed);

    private sealed class StreamPassResult
    {
        public StringBuilder Text { get; } = new();
        public List<OpenAiToolCall> ToolCalls { get; } = [];
        public string? FinishReason { get; set; }
    }

    private sealed class ToolCallAccumulator(int index)
    {
        public int Index { get; } = index;
        public string? Id { get; set; }
        public string? Name { get; set; }
        public StringBuilder Arguments { get; } = new();
    }

    private sealed class ToolCallingNotSupportedException(string message) : Exception(message);
}
