// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Waterfall.Services.Llm;

/// <summary>
/// Реалізація <see cref="IDecisionModelClient"/> поверх OpenRouter Decisions API
/// (<c>POST https://openrouter.ai/api/alpha/decisions</c>, модель <c>liquid/d1.3-ultra</c>).
/// Не генерує вихідних токенів; за відсутності ключа OpenRouter або збою повертає <c>null</c>,
/// щоб консультант прозоро відкотився на стандартні LLM-кроки.
/// </summary>
public sealed class OpenRouterDecisionModelClient : IDecisionModelClient, IDisposable
{
    public const string DefaultModel = "liquid/d1.3-ultra";
    private const string DefaultDecisionsEndpoint = "https://openrouter.ai/api/alpha/decisions";
    private const string OpenRouterProviderName = "openrouter";

    private static readonly string[] ScoreCriteria =
    [
        "0: Wrong role or explicitly violates hard user constraints (wrong format/city/experience/salary)",
        "1: Partially relevant role or adjacent match, or missing explicit confirmation of a constraint",
        "2: Strong match that satisfies the user's role and all stated constraints"
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly IOptions<LlmOptions> _options;
    private readonly ILogger<OpenRouterDecisionModelClient> _logger;
    private readonly string _endpoint;
    private readonly string _model;

    public OpenRouterDecisionModelClient(
        IOptions<LlmOptions> options,
        ILogger<OpenRouterDecisionModelClient> logger,
        HttpClient? httpClient = null,
        string? endpoint = null,
        string? model = null)
    {
        _options = options;
        _logger = logger;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient();
        _endpoint = string.IsNullOrWhiteSpace(endpoint) ? DefaultDecisionsEndpoint : endpoint;
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model;
    }

    /// <inheritdoc />
    public async Task<double?> ClassifySearchIntentProbabilityAsync(string state, CancellationToken ct = default)
    {
        string? apiKey = ResolveOpenRouterKey();
        if (apiKey is null)
        {
            return null;
        }

        object payload = new
        {
            model = _model,
            state,
            questions = new Dictionary<string, object>
            {
                ["intent"] = new
                {
                    type = "choice",
                    instructions =
                        "Classify whether the latest user message asks to run or update a job search ('search': new search, " +
                        "changing/adding/removing criteria like salary/city/format/skills, vague job wishes, or asking for more jobs) " +
                        "OR is conversational without needing a new search ('chat': greeting, thanks, goodbye, insult/off-topic, " +
                        "question about the assistant, or follow-up comparing/discussing already-shown vacancies).",
                    criteria = new Dictionary<string, string>
                    {
                        ["search"] = "User wants to search for jobs, refine/change/clear search criteria, express job preferences, or see more jobs",
                        ["chat"] = "Greeting, thanks, goodbye, off-topic/insult, question about the assistant, or follow-up discussing/comparing already-shown jobs without changing criteria"
                    }
                }
            }
        };

        using JsonDocument? doc = await SendDecisionRequestAsync(apiKey, payload, ct);
        if (doc is null
            || !doc.RootElement.TryGetProperty("answers", out JsonElement answers)
            || !answers.TryGetProperty("intent", out JsonElement intentEl)
            || !intentEl.TryGetProperty("probabilities", out JsonElement probs)
            || !probs.TryGetProperty("search", out JsonElement searchProbEl)
            || !searchProbEl.TryGetDouble(out double searchProb))
        {
            return null;
        }

        return searchProb;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DecisionScoreResult>?> ScoreCandidatesAsync(
        string state,
        IReadOnlyList<(string Key, string Instructions)> questions,
        CancellationToken ct = default)
    {
        if (questions.Count == 0)
        {
            return Array.Empty<DecisionScoreResult>();
        }

        string? apiKey = ResolveOpenRouterKey();
        if (apiKey is null)
        {
            return null;
        }

        Dictionary<string, object> questionMap = new(questions.Count, StringComparer.Ordinal);
        foreach ((string key, string instructions) in questions)
        {
            questionMap[key] = new
            {
                type = "score",
                instructions,
                criteria = ScoreCriteria
            };
        }

        object payload = new
        {
            model = _model,
            state,
            questions = questionMap
        };

        using JsonDocument? doc = await SendDecisionRequestAsync(apiKey, payload, ct);
        if (doc is null || !doc.RootElement.TryGetProperty("answers", out JsonElement answers))
        {
            return null;
        }

        List<DecisionScoreResult> results = new(questions.Count);
        foreach ((string key, _) in questions)
        {
            if (!answers.TryGetProperty(key, out JsonElement ansEl)
                || !ansEl.TryGetProperty("score", out JsonElement scoreEl)
                || !scoreEl.TryGetDouble(out double score))
            {
                continue;
            }

            double strongProb = 0.0;
            if (ansEl.TryGetProperty("probabilities", out JsonElement probs)
                && probs.TryGetProperty("2", out JsonElement p2El)
                && p2El.TryGetDouble(out double p2))
            {
                strongProb = p2;
            }

            results.Add(new DecisionScoreResult(key, score, strongProb));
        }

        return results.Count == 0 ? null : results;
    }

    private string? ResolveOpenRouterKey()
    {
        if (!LlmOptionsLookup.TryGetProvider(_options.Value, OpenRouterProviderName, out LlmProviderOptions? provider)
            || provider is null)
        {
            return null;
        }

        return LlmApiKeyResolver.Resolve(provider);
    }

    private async Task<JsonDocument?> SendDecisionRequestAsync(string apiKey, object payload, CancellationToken ct)
    {
        TimeSpan timeout = _options.Value.AttemptTimeout > TimeSpan.Zero
            ? _options.Value.AttemptTimeout
            : TimeSpan.FromSeconds(12);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        using HttpRequestMessage request = new(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/ukma-fin-ssdm-2026/waterfall");
        request.Headers.TryAddWithoutValidation("X-Title", "Waterfall Decision Router");

        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, linked.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Decision model {Model} returned HTTP {StatusCode}; falling back to standard LLM step",
                    _model,
                    (int)response.StatusCode);
                return null;
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token);
            return await JsonDocument.ParseAsync(stream, cancellationToken: linked.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Decision model {Model} request failed; falling back to standard LLM step", _model);
            return null;
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
