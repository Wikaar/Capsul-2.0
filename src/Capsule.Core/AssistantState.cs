namespace Capsule.Core;

public sealed class AssistantStateService : IAssistantState
{
    private AssistantState _current = AssistantState.Standby;
    public AssistantState Current => _current;
    public event EventHandler<AssistantState>? Changed;

    public void Set(AssistantState state)
    {
        if (_current == state) return;
        _current = state;
        Changed?.Invoke(this, state);
    }
}
