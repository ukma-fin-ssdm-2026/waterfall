// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using Microsoft.Extensions.AI;
using Waterfall.Services.Llm;

namespace Waterfall.Services.Tests;

/// <summary>
/// Обгортка для провайдера, чий SDK губить схему структурованої відповіді (Anthropic): схема має дійти
/// до моделі текстом, а JSON у markdown-блоці — розібратися; звичайні відповіді лишаються як є.
/// </summary>
public sealed class JsonSchemaPromptChatClientTests
{
    private sealed record Extracted(string? City, int? Months);

    [Fact]
    public async Task StructuredRequest_GetsSchemaInPrompt_AndFencedJsonIsParsed()
    {
        // Так відповів claude-haiku-5-5, коли SDK відкинув схему з nullable-полями
        CapturingChatClient inner = new("```json\n{\"city\": \"Львів\", \"months\": 12}\n```");
        IChatClient client = new JsonSchemaPromptChatClient(inner);

        ChatResponse<Extracted> response = await client.GetResponseAsync<Extracted>(
            [new ChatMessage(ChatRole.User, "водій у Львові, рік досвіду")]);

        Assert.Equal(new Extracted("Львів", 12), response.Result);
        ChatMessage instruction = inner.Received![0];
        Assert.Equal(ChatRole.System, instruction.Role);
        // Шаблон самого об'єкта, а не JSON Schema: сиру схему модель копіювала разом з «$schema» і «properties»
        Assert.Contains("{\"city\": string | null, \"months\": integer | null}", instruction.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("$schema", instruction.Text, StringComparison.Ordinal);
        Assert.Equal("водій у Львові, рік досвіду", inner.Received[^1].Text);
    }

    [Fact]
    public async Task StructuredRequest_PlainJson_IsLeftAsIs()
    {
        IChatClient client = new JsonSchemaPromptChatClient(new CapturingChatClient("{\"city\":\"Київ\",\"months\":null}"));

        ChatResponse<Extracted> response = await client.GetResponseAsync<Extracted>([new ChatMessage(ChatRole.User, "Київ")]);

        Assert.Equal(new Extracted("Київ", null), response.Result);
    }

    [Fact]
    public async Task PlainChat_IsNotTouched()
    {
        // У звичайній відповіді блок коду — це зміст, а не обгортка
        const string answer = "```json\n{\"a\": 1}\n```";
        CapturingChatClient inner = new(answer);
        IChatClient client = new JsonSchemaPromptChatClient(inner);

        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "покажи приклад JSON")]);

        Assert.Equal(answer, response.Text);
        Assert.Single(inner.Received!);
    }

    private sealed class CapturingChatClient(string reply) : IChatClient
    {
        public List<ChatMessage>? Received { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Received = [.. messages];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
