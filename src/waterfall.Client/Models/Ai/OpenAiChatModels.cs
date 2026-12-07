// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Waterfall.Client.Models.Ai;

/// <summary>OpenAI-сумісний запит до <c>POST /chat/completions</c> зі стрімінгом та підтримкою tool calling.</summary>
internal sealed record OpenAiChatRequest
{
    [JsonPropertyName("model")]
    public string Model { get; init; } = string.Empty;

    [JsonPropertyName("messages")]
    public IReadOnlyList<OpenAiChatMessage> Messages { get; init; } = Array.Empty<OpenAiChatMessage>();

    [JsonPropertyName("stream")]
    public bool Stream { get; init; } = true;

    [JsonPropertyName("temperature")]
    public double Temperature { get; init; } = 0.3;

    [JsonPropertyName("max_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; init; }

    [JsonPropertyName("reasoning_effort")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; init; }

    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OpenAiToolDefinition>? Tools { get; init; }

    [JsonPropertyName("tool_choice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolChoice { get; init; }
}

internal sealed record OpenAiChatMessage
{
    [JsonPropertyName("role")]
    public string Role { get; init; } = string.Empty;

    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; init; }

    [JsonPropertyName("tool_calls")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OpenAiToolCall>? ToolCalls { get; init; }

    [JsonPropertyName("tool_call_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolCallId { get; init; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }
}

internal sealed record OpenAiToolDefinition
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "function";

    [JsonPropertyName("function")]
    public OpenAiToolFunction Function { get; init; } = new();
}

internal sealed record OpenAiToolFunction
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("parameters")]
    public JsonElement Parameters { get; init; }
}

internal sealed record OpenAiToolCall
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; init; } = "function";

    [JsonPropertyName("function")]
    public OpenAiToolCallFunction Function { get; init; } = new();
}

internal sealed record OpenAiToolCallFunction
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("arguments")]
    public string Arguments { get; init; } = "{}";
}

internal sealed record OpenAiStreamChunk
{
    [JsonPropertyName("choices")]
    public IReadOnlyList<OpenAiStreamChoice>? Choices { get; init; }
}

internal sealed record OpenAiStreamChoice
{
    [JsonPropertyName("delta")]
    public OpenAiStreamDelta? Delta { get; init; }

    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; init; }
}

internal sealed record OpenAiStreamDelta
{
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    [JsonPropertyName("tool_calls")]
    public IReadOnlyList<OpenAiStreamToolCallDelta>? ToolCalls { get; init; }
}

internal sealed record OpenAiStreamToolCallDelta
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("function")]
    public OpenAiStreamToolCallFunctionDelta? Function { get; init; }
}

internal sealed record OpenAiStreamToolCallFunctionDelta
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("arguments")]
    public string? Arguments { get; init; }
}

internal sealed record SearchVacanciesToolArgs
{
    [JsonPropertyName("search")]
    public string? Search { get; init; }

    [JsonPropertyName("work_format")]
    public string? WorkFormat { get; init; }

    [JsonPropertyName("min_salary")]
    public decimal? MinSalary { get; init; }

    [JsonPropertyName("max_salary")]
    public decimal? MaxSalary { get; init; }

    [JsonPropertyName("salary_currency")]
    public string? SalaryCurrency { get; init; }

    [JsonPropertyName("max_experience_months")]
    public int? MaxExperienceMonths { get; init; }

    [JsonPropertyName("location")]
    public string? Location { get; init; }

    [JsonPropertyName("skills")]
    public IReadOnlyList<string>? Skills { get; init; }

    [JsonPropertyName("limit")]
    public int? Limit { get; init; }
}

internal sealed record OpenAiErrorEnvelope
{
    [JsonPropertyName("error")]
    public OpenAiErrorDetail? Error { get; init; }
}

internal sealed record OpenAiErrorDetail
{
    [JsonPropertyName("message")]
    public string? Message { get; init; }
}
