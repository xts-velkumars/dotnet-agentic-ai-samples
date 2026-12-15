using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace InvoiceAssistant.Measurement;

/// <summary>
/// A stand-in for a real model. Each call returns the next scripted response and
/// records exactly what the agent sent: messages, instructions and tool definitions.
/// Used to measure context size and to test the wiring without an API key.
/// </summary>
public sealed class ScriptedChatClient(params Func<ChatResponse>[] script) : IChatClient
{
    private int _next;

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = [];

    public static ChatResponse Call(string name, Dictionary<string, object?>? arguments = null) =>
        new(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent($"call_{Guid.NewGuid():N}", name, arguments)]));

    public static ChatResponse Reply(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(([.. messages], options));
        var step = _next < script.Length ? script[_next++] : () => Reply("Done.");
        return Task.FromResult(step());
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
            yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}
