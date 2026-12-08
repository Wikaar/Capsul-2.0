namespace Capsule.AI;

public sealed class ProviderRegistry
{
    private readonly Dictionary<string, Capsule.Core.IChatProvider> _providers = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<Capsule.Core.IChatProvider> Providers => _providers.Values.ToArray();
    public void Add(Capsule.Core.IChatProvider provider) => _providers[provider.Name] = provider;
    public bool TryGet(string name, out Capsule.Core.IChatProvider? provider) => _providers.TryGetValue(name, out provider);
    public Capsule.Core.IChatProvider GetRequired(string name) => _providers.TryGetValue(name, out var provider)
        ? provider : throw new KeyNotFoundException($"AI provider '{name}' is not registered.");
}