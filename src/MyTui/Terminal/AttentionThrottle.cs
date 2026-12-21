namespace MyTui.Terminal;

/// <summary>
/// Per-session cooldown limiter for forwarding child attention signals to the host terminal.
/// </summary>
internal sealed class AttentionThrottle
{
    internal const long DefaultCooldownMs = 1500;

    private readonly long _cooldownMs;
    private readonly Dictionary<Guid, long> _nextAllowedAt = [];

    internal AttentionThrottle(long cooldownMs = DefaultCooldownMs)
    {
        if (cooldownMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cooldownMs), "Cooldown must be non-negative.");
        }

        _cooldownMs = cooldownMs;
    }

    internal bool TryAcquire(Guid sessionId, long nowMs)
    {
        if (_nextAllowedAt.TryGetValue(sessionId, out long nextAllowed) && nowMs < nextAllowed)
        {
            return false;
        }

        _nextAllowedAt[sessionId] = nowMs + _cooldownMs;
        return true;
    }

    internal void Forget(Guid sessionId) => _nextAllowedAt.Remove(sessionId);
}
