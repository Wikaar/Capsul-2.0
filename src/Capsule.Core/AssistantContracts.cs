namespace Capsule.Core;

public enum AssistantState { Standby, Listening, Thinking, Speaking, Error, Approval }

public sealed record ChatToolCall(string Id, string Name, string ArgumentsJson);
public sealed record ChatToolDefinition(string Name, string Description, string ParametersJson);
public sealed record ChatMessage(
    string Role,
    string Content,
    DateTimeOffset CreatedAt,
    string? Name = null,
    string? ToolCallId = null,
    IReadOnlyList<ChatToolCall>? ToolCalls = null);
public sealed record ChatRequest(
    IReadOnlyList<ChatMessage> Messages,
    string? SystemPrompt = null,
    IReadOnlyList<ChatToolDefinition>? Tools = null);
public sealed record ChatResponse(
    string Text,
    string Provider,
    string Model,
    IReadOnlyList<ChatToolCall>? ToolCalls = null);

public interface IChatProvider
{
    string Name { get; }
    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);
}

public interface ITextToSpeechProvider
{
    string Name { get; }
    Task<byte[]> SynthesizeAsync(string text, CancellationToken cancellationToken = default);
}

public interface IAssistantState
{
    AssistantState Current { get; }
    event EventHandler<AssistantState>? Changed;
    void Set(AssistantState state);
}
