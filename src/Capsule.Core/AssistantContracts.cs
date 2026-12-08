namespace Capsule.Core;

public enum AssistantState { Standby, Listening, Thinking, Speaking, Error }

public sealed record ChatMessage(string Role, string Content, DateTimeOffset CreatedAt);
public sealed record ChatRequest(IReadOnlyList<ChatMessage> Messages, string? SystemPrompt = null);
public sealed record ChatResponse(string Text, string Provider, string Model);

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
