using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Publishing;

/// <summary>Singleton: um balde por chat + um global, como pedem os limites do Telegram.</summary>
public sealed class PublishRateLimiter(IOptions<PublishingOptions> options, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, TokenBucket> _perChat = new();
    private readonly Lock _gate = new();
    private TokenBucket? _global;

    public bool TryAcquire(string chatId, out TimeSpan wait)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            _global ??= new TokenBucket(options.Value.GlobalMessagesPerSecond, options.Value.GlobalMessagesPerSecond, now);
            var chat = _perChat.GetOrAdd(chatId, _ => new TokenBucket(1, options.Value.PerChatMessagesPerMinute / 60.0, now));

            if (!_global.TryTake(now, out wait)) return false;
            if (!chat.TryTake(now, out wait)) return false;
            return true;
        }
    }

    /// <summary>Zera os baldes (ex.: após mudar limites em runtime; também usado nos testes).</summary>
    public void Clear()
    {
        lock (_gate) { _perChat.Clear(); _global = null; }
    }

    public void Penalize(string chatId, TimeSpan retryAfter)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            _perChat.GetOrAdd(chatId, _ => new TokenBucket(1, options.Value.PerChatMessagesPerMinute / 60.0, now)).Penalize(now, retryAfter);
        }
    }
}
