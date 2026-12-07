// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text.Json.Serialization;

namespace Waterfall.Client.Models.Ai;

/// <summary>Мінімальний OpenAI-сумісний запит до <c>POST /chat/completions</c> зі стрімінгом.</summary>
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
}

internal sealed record OpenAiChatMessage
{
    [JsonPropertyName("role")]
    public string Role { get; init; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; init; } = string.Empty;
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
}

internal sealed record OpenAiStreamDelta
{
    [JsonPropertyName("content")]
    public string? Content { get; init; }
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
