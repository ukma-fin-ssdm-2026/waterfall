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

namespace Waterfall.Client.Services;

/// <summary>
/// Прямий OpenAI-сумісний клієнт ШІ-консультанта (<c>POST {BaseUrl}/chat/completions</c>, <c>stream: true</c>)
/// для роботи в офлайн-режимі без Waterfall API сервера (OpenRouter, OpenAI, Groq, Ollama тощо).
/// </summary>
public sealed class DirectOpenAiConsultantService : IOfflineAiConsultantService
{
    private const int MaxHistoryMessages = 12;
    private const int MaxContextVacancies = 6;
    private static readonly ClientJsonContext Json = ClientJsonContext.Default;

    private readonly HttpClient _http;
    private readonly ILocalAiConfigStore _config;
    private readonly ILocalVacancyStore? _localVacancies;
    private readonly List<OpenAiChatMessage> _history = [];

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

        IReadOnlyList<VacancyDto> matched = await FindRelevantLocalVacanciesAsync(text, ct);
        if (matched.Count > 0)
        {
            yield return new AiVacanciesEvent { Items = matched, Exact = true };
        }

        List<OpenAiChatMessage> messages =
        [
            new OpenAiChatMessage { Role = "system", Content = BuildChatSystemPrompt(matched) }
        ];
        messages.AddRange(_history);
        messages.Add(new OpenAiChatMessage { Role = "user", Content = text });

        StringBuilder assistantReply = new();
        await foreach (AiStreamEvent streamEvent in StreamChatCompletionAsync(messages, apiKey, ct))
        {
            if (streamEvent is AiDeltaEvent delta)
            {
                assistantReply.Append(delta.Text);
            }

            yield return streamEvent;
        }

        if (assistantReply.Length > 0)
        {
            _history.Add(new OpenAiChatMessage { Role = "user", Content = text });
            _history.Add(new OpenAiChatMessage { Role = "assistant", Content = assistantReply.ToString() });
            while (_history.Count > MaxHistoryMessages)
            {
                _history.RemoveAt(0);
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

        List<OpenAiChatMessage> messages =
        [
            new OpenAiChatMessage
            {
                Role = "system",
                Content = "Ти — кар'єрний ШІ-консультант Waterfall. Відповідай українською, стисло й структуровано: розбери вимоги, сильні сторони, можливі ризики та що варто підтягнути кандидату. Якщо вакансій кілька — порівняй їх."
            },
            new OpenAiChatMessage
            {
                Role = "user",
                Content = BuildAnalysisPrompt(vacancies)
            }
        ];

        await foreach (AiStreamEvent streamEvent in StreamChatCompletionAsync(messages, apiKey, ct))
        {
            yield return streamEvent;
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

    private async IAsyncEnumerable<AiStreamEvent> StreamChatCompletionAsync(
        IReadOnlyList<OpenAiChatMessage> messages,
        string? apiKey,
        [EnumeratorCancellation] CancellationToken ct)
    {
        Uri endpoint = new(_config.BaseUrl, "chat/completions");
        OpenAiChatRequest payload = new()
        {
            Model = _config.Model,
            Messages = messages,
            Stream = true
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

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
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

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string? providerMsg = await TryReadProviderErrorAsync(response, ct);
                throw BuildProviderException(response.StatusCode, providerMsg);
            }

            using Stream stream = await response.Content.ReadAsStreamAsync(ct);
            SseParser<string> parser = SseParser.Create(stream);
            await foreach (SseItem<string> item in parser.EnumerateAsync(ct))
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

                string? content = chunk?.Choices is { Count: > 0 } choices ? choices[0].Delta?.Content : null;
                if (!string.IsNullOrEmpty(content))
                {
                    yield return new AiDeltaEvent { Text = content };
                }
            }
        }

        yield return new AiDoneEvent();
    }

    private async Task<IReadOnlyList<VacancyDto>> FindRelevantLocalVacanciesAsync(string prompt, CancellationToken ct)
    {
        if (_localVacancies is null)
        {
            return Array.Empty<VacancyDto>();
        }

        IReadOnlyList<VacancyDto> all;
        try
        {
            all = await _localVacancies.GetAllAsync(ct);
        }
        catch
        {
            return Array.Empty<VacancyDto>();
        }

        if (all.Count == 0)
        {
            return Array.Empty<VacancyDto>();
        }

        string[] tokens = prompt
            .Split([' ', '\t', '\r', '\n', ',', '.', '!', '?', ';', ':', '(', ')', '/', '\\', '"', '\''], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (tokens.Length == 0)
        {
            return all.Take(MaxContextVacancies).ToList();
        }

        List<(VacancyDto Vacancy, int Score)> scored = [];
        foreach (VacancyDto v in all)
        {
            int score = 0;
            foreach (string token in tokens)
            {
                if (!string.IsNullOrEmpty(v.Title) && v.Title.Contains(token, StringComparison.OrdinalIgnoreCase)) score += 3;
                if (v.Skills is not null && v.Skills.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase))) score += 3;
                if (!string.IsNullOrEmpty(v.Category) && v.Category.Contains(token, StringComparison.OrdinalIgnoreCase)) score += 2;
                if (!string.IsNullOrEmpty(v.Location) && v.Location.Contains(token, StringComparison.OrdinalIgnoreCase)) score += 2;
                if (!string.IsNullOrEmpty(v.Company) && v.Company.Contains(token, StringComparison.OrdinalIgnoreCase)) score += 1;
            }

            if (score > 0)
            {
                scored.Add((v, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(MaxContextVacancies)
            .Select(x => x.Vacancy)
            .ToList();
    }

    private static string BuildChatSystemPrompt(IReadOnlyList<VacancyDto> localVacancies)
    {
        StringBuilder sb = new();
        sb.AppendLine("Ти — ШІ-консультант з пошуку роботи Waterfall (працюєш у локальному офлайн-режимі без сервера).");
        sb.AppendLine("Відповідай українською мовою, лаконічно й по суті. Не вигадуй вакансії, яких немає в переліку нижче.");

        if (localVacancies.Count == 0)
        {
            sb.AppendLine("У локальній базі зараз не знайдено вакансій за ключовими словами запиту — дай загальну кар'єрну пораду або запропонуй зібрати вакансії у вкладці «Каталог».");
            return sb.ToString();
        }

        sb.AppendLine("Ось релевантні вакансії з локальної бази користувача:");
        for (int i = 0; i < localVacancies.Count; i++)
        {
            sb.Append(i + 1).Append(". ").AppendLine(FormatVacancySummary(localVacancies[i]));
        }

        return sb.ToString();
    }

    private static string BuildAnalysisPrompt(IReadOnlyList<VacancyDto> vacancies)
    {
        StringBuilder sb = new();
        sb.AppendLine(vacancies.Count == 1
            ? "Проаналізуй цю вакансію:"
            : $"Проаналізуй і порівняй ці {vacancies.Count} вакансії:");

        for (int i = 0; i < vacancies.Count; i++)
        {
            VacancyDto v = vacancies[i];
            sb.AppendLine();
            sb.Append($"### {i + 1}. ").AppendLine(FormatVacancySummary(v));
            if (!string.IsNullOrWhiteSpace(v.Description))
            {
                string snippet = v.Description.Length > 1200 ? v.Description[..1200] + "…" : v.Description;
                sb.AppendLine("Опис: " + snippet);
            }
        }

        return sb.ToString();
    }

    private static string FormatVacancySummary(VacancyDto v)
    {
        List<string> parts = [v.Title];
        if (!string.IsNullOrWhiteSpace(v.Company)) parts.Add($"компанія: {v.Company}");
        if (!string.IsNullOrWhiteSpace(v.Location)) parts.Add($"локація: {v.Location}");
        string? salary = FormatSalary(v);
        if (salary is not null) parts.Add($"зарплата: {salary}");
        if (!string.IsNullOrWhiteSpace(v.Experience)) parts.Add($"досвід: {v.Experience}");
        if (v.Skills is { Count: > 0 }) parts.Add($"навички: {string.Join(", ", v.Skills.Take(8))}");
        return string.Join(" | ", parts);
    }

    private static string? FormatSalary(VacancyDto v)
    {
        string currency = string.IsNullOrWhiteSpace(v.Currency) ? string.Empty : $" {v.Currency.Trim()}";
        return (v.SalaryMin, v.SalaryMax) switch
        {
            ({ } min, { } max) when min == max => $"{min:0}{currency}",
            ({ } min, { } max) => $"{min:0}–{max:0}{currency}",
            ({ } min, null) => $"від {min:0}{currency}",
            (null, { } max) => $"до {max:0}{currency}",
            _ => null
        };
    }

    private static async Task<string?> TryReadProviderErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            OpenAiErrorEnvelope? envelope = await response.Content.ReadFromJsonAsync(Json.OpenAiErrorEnvelope, ct);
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
}
