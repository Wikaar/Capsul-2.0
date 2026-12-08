namespace Capsule.Agents;

public sealed record AgentTool(string Name, string Description, Func<string, CancellationToken, Task<string>> ExecuteAsync);

public interface IAgentToolRegistry
{
    IReadOnlyCollection<AgentTool> Tools { get; }
    void Register(AgentTool tool);
    Task<string> ExecuteAsync(string name, string arguments, CancellationToken cancellationToken = default);
}

public sealed class AgentToolRegistry : IAgentToolRegistry
{
    private readonly Dictionary<string, AgentTool> _tools = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<AgentTool> Tools => _tools.Values.ToArray();

    public void Register(AgentTool tool)
    {
        if (!_tools.TryAdd(tool.Name, tool))
            throw new InvalidOperationException($"Tool '{tool.Name}' is already registered.");
    }

    public Task<string> ExecuteAsync(string name, string arguments, CancellationToken cancellationToken = default)
    {
        if (!_tools.TryGetValue(name, out var tool))
            throw new KeyNotFoundException($"Tool '{name}' is not registered.");
        return tool.ExecuteAsync(arguments, cancellationToken);
    }
}
