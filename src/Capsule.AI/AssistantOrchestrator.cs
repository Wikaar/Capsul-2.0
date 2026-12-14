namespace Capsule.AI;

public sealed class AssistantOrchestrator
{
    private readonly ProviderRegistry _providers;
    private readonly Capsule.Core.IAssistantState _state;
    public AssistantOrchestrator(ProviderRegistry providers, Capsule.Core.IAssistantState state)
    { _providers = providers; _state = state; }

    public async Task<Capsule.Core.ChatResponse> AskAsync(string provider, Capsule.Core.ChatRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            _state.Set(Capsule.Core.AssistantState.Thinking);
            var result = await _providers.GetRequired(provider).CompleteAsync(request, cancellationToken);
            // The orchestrator does not play audio, so it must not report Speaking: the caller that starts
            // speech output owns that state. Previously Speaking was set and immediately overwritten.
            _state.Set(Capsule.Core.AssistantState.Standby);
            return result;
        }
        catch
        {
            _state.Set(Capsule.Core.AssistantState.Error);
            throw;
        }
    }
}