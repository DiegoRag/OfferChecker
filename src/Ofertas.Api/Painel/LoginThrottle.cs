using System.Collections.Concurrent;

namespace Ofertas.Api.Painel;

/// <summary>
/// Bloqueia o login por alguns minutos depois de várias chaves erradas vindas do mesmo IP.
/// Só conta falhas: quem acerta a chave nunca é atrasado.
/// Atrás de proxy reverso, configure ForwardedHeaders; senão todos parecem o mesmo IP.
/// </summary>
public sealed class LoginThrottle(TimeProvider clock)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5);

    private sealed record Entry(int Failures, DateTimeOffset? LockedUntil);
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public bool IsLocked(string key, out TimeSpan remaining)
    {
        remaining = TimeSpan.Zero;
        if (!_entries.TryGetValue(key, out var e) || e.LockedUntil is not { } until) return false;
        remaining = until - clock.GetUtcNow();
        if (remaining > TimeSpan.Zero) return true;
        _entries.TryRemove(key, out _);
        return false;
    }

    public void RegisterFailure(string key)
    {
        var now = clock.GetUtcNow();
        _entries.AddOrUpdate(key,
            _ => new Entry(1, null),
            (_, old) => old.Failures + 1 >= MaxFailures ? new Entry(0, now + LockFor) : old with { Failures = old.Failures + 1 });
    }

    public void Reset(string key) => _entries.TryRemove(key, out _);

    /// <summary>Zera tudo (operação manual; também usado nos testes).</summary>
    public void Clear() => _entries.Clear();
}
