namespace Capsule.Core;

/// <summary>One microphone owner per host. A stale release cannot clear a newer session.</summary>
public sealed class MicrophoneCoordinator
{
    public static MicrophoneCoordinator Shared { get; } = new();
    private Lease? _active;

    public IDisposable Acquire(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var lease = new Lease(this, owner);
        if (Interlocked.CompareExchange(ref _active, lease, null) is { } current)
            throw new MicrophoneBusyException(current.Owner);
        return lease;
    }

    private sealed class Lease(MicrophoneCoordinator coordinator, string owner) : IDisposable
    {
        public string Owner { get; } = owner;
        public void Dispose() => Interlocked.CompareExchange(ref coordinator._active, null, this);
    }
}

public sealed class MicrophoneBusyException(string owner)
    : InvalidOperationException($"Микрофон занят ({owner}). Остановите запись в этом режиме. / Stop {owner} before using the microphone.")
{
    public string Owner { get; } = owner;
}
