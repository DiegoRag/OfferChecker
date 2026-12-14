namespace Ofertas.Domain.Publishing;

/// <summary>
/// Token bucket com tempo injetado (testável). Não é thread-safe: o publicador
/// chama a partir de um único loop.
/// </summary>
public sealed class TokenBucket
{
    private readonly double _capacity;
    private readonly double _tokensPerSecond;
    private double _tokens;
    private DateTimeOffset _last;

    public TokenBucket(double capacity, double tokensPerSecond, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tokensPerSecond);
        _capacity = capacity;
        _tokensPerSecond = tokensPerSecond;
        _tokens = capacity;
        _last = now;
    }

    /// <summary>Tenta consumir 1 token. Se não houver, devolve quanto esperar.</summary>
    public bool TryTake(DateTimeOffset now, out TimeSpan wait)
    {
        Refill(now);
        if (_tokens >= 1)
        {
            _tokens -= 1;
            wait = TimeSpan.Zero;
            return true;
        }
        wait = TimeSpan.FromSeconds((1 - _tokens) / _tokensPerSecond);
        return false;
    }

    /// <summary>O servidor mandou esperar (HTTP 429 retry_after): zera o balde até lá.</summary>
    public void Penalize(DateTimeOffset now, TimeSpan retryAfter)
    {
        _tokens = -retryAfter.TotalSeconds * _tokensPerSecond;
        _last = now;
    }

    private void Refill(DateTimeOffset now)
    {
        var elapsed = (now - _last).TotalSeconds;
        if (elapsed > 0)
        {
            _tokens = Math.Min(_capacity, _tokens + elapsed * _tokensPerSecond);
            _last = now;
        }
    }
}
