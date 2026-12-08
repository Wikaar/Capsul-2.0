using System.Text.Json;
using System.Text.Encodings.Web;

namespace Capsule.Memory;

/// <summary>Small local JSON conversation store. The caller chooses a user-data path and controls retention.</summary>
public sealed class ConversationStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public ConversationStore(string filePath) => _filePath = filePath;

    public async Task<IReadOnlyList<Capsule.Core.ChatMessage>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath)) return Array.Empty<Capsule.Core.ChatMessage>();
            await using var stream = File.OpenRead(_filePath);
            return await JsonSerializer.DeserializeAsync<List<Capsule.Core.ChatMessage>>(stream, Options, cancellationToken)
                   ?? new List<Capsule.Core.ChatMessage>();
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(IEnumerable<Capsule.Core.ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var temp = _filePath + ".tmp";
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, messages, Options, cancellationToken);
            File.Move(temp, _filePath, true);
        }
        finally { _gate.Release(); }
    }
}
