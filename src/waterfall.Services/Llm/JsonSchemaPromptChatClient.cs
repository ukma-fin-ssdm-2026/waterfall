// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace Waterfall.Services.Llm;

/// <summary>
/// Страховка структурованих відповідей для провайдера, чий SDK може не передати схему моделі.
/// SDK Anthropic (13.3.0) мовчки відкидає схему з nullable-полями (<c>"type": ["string", "null"]</c>),
/// яку генерує <c>GetResponseAsync&lt;T&gt;</c>: модель тоді вигадує власні поля й загортає JSON
/// у markdown-блок, і розбір падає. Тож схему дублюємо текстом в інструкції, а обгортку
/// <c>```json … ```</c> знімаємо з відповіді. Якщо SDK схему таки передав, обидва кроки нешкідливі.
/// </summary>
public sealed class JsonSchemaPromptChatClient : DelegatingChatClient
{
    // Уся відповідь — один блок коду: ```json\n{…}\n``` (мова блоку необов'язкова)
    private static readonly Regex MarkdownFence = new(
        @"^\s*```[a-zA-Z]*[ \t]*\r?\n(?<json>[\s\S]*?)\r?\n?```\s*$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>Створює обгортку над клієнтом провайдера.</summary>
    /// <param name="innerClient">Клієнт провайдера.</param>
    public JsonSchemaPromptChatClient(IChatClient innerClient)
        : base(innerClient)
    {
    }

    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (options?.ResponseFormat is not ChatResponseFormatJson { Schema: { } schema })
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        // Сиру JSON Schema модель копіює («$schema», «properties»…), тож показуємо шаблон самого об'єкта
        List<ChatMessage> withSchema = [.. messages];
        withSchema.Insert(0, new ChatMessage(
            ChatRole.System,
            "Відповідай лише одним JSON-значенням без markdown і пояснень, такої форми "
            + "(тип після двокрапки; null — коли значення невідоме):\n" + DescribeShape(schema)));

        ChatResponse response = await base.GetResponseAsync(withSchema, options, cancellationToken).ConfigureAwait(false);
        UnwrapMarkdown(response);
        return response;
    }

    /// <summary>
    /// Стислий шаблон значення за схемою: <c>{"search": string | null, "work_format": [string] | null}</c>.
    /// </summary>
    /// <param name="schema">JSON Schema, яку згенерував <c>GetResponseAsync&lt;T&gt;</c>.</param>
    /// <returns>Опис форми для інструкції моделі.</returns>
    private static string DescribeShape(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return "any";
        }

        List<string> types = [];
        if (schema.TryGetProperty("type", out JsonElement type))
        {
            if (type.ValueKind == JsonValueKind.Array)
            {
                types.AddRange(type.EnumerateArray().Select(t => t.GetString() ?? "any"));
            }
            else
            {
                types.Add(type.GetString() ?? "any");
            }
        }

        if (schema.TryGetProperty("enum", out JsonElement values) && values.ValueKind == JsonValueKind.Array)
        {
            return string.Join(" | ", values.EnumerateArray().Select(v => v.GetRawText()));
        }

        if (types.Count == 0)
        {
            foreach (string combinator in new[] { "anyOf", "oneOf" })
            {
                if (schema.TryGetProperty(combinator, out JsonElement variants) && variants.ValueKind == JsonValueKind.Array)
                {
                    return string.Join(" | ", variants.EnumerateArray().Select(DescribeShape));
                }
            }

            return "any";
        }

        return string.Join(" | ", types.Select(t => t switch
        {
            "object" when schema.TryGetProperty("properties", out JsonElement properties) =>
                "{" + string.Join(", ", properties.EnumerateObject().Select(p => $"\"{p.Name}\": {DescribeShape(p.Value)}")) + "}",
            "array" when schema.TryGetProperty("items", out JsonElement items) => "[" + DescribeShape(items) + "]",
            _ => t
        }));
    }

    /// <summary>Знімає з тексту відповіді обгортку <c>```json … ```</c>, якщо вона охоплює всю відповідь.</summary>
    /// <param name="response">Відповідь провайдера; змінюється на місці.</param>
    private static void UnwrapMarkdown(ChatResponse response)
    {
        foreach (ChatMessage message in response.Messages)
        {
            foreach (TextContent text in message.Contents.OfType<TextContent>())
            {
                Match match = MarkdownFence.Match(text.Text ?? string.Empty);
                if (match.Success)
                {
                    text.Text = match.Groups["json"].Value.Trim();
                }
            }
        }
    }
}
