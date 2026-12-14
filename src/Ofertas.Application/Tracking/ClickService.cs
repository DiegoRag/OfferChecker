using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Metrics;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Tracking;

public sealed class ClickService(IAppDbContext db, IOptions<AppOptions> app, TimeProvider clock)
{
    /// <summary>Registra o clique e devolve o destino. Null = código inexistente.</summary>
    public async Task<string?> RegisterAsync(string shortCode, string? ip, string? userAgent, CancellationToken ct)
    {
        var link = await db.AffiliateLinks.AsNoTracking().SingleOrDefaultAsync(l => l.ShortCode == shortCode, ct);
        if (link is null) return null;

        var now = clock.GetUtcNow();
        db.Clicks.Add(new Click
        {
            AffiliateLinkId = link.Id,
            ClickedAt = now,
            VisitorHash = VisitorHash(ip, userAgent, now),
            IsProbableBot = UserAgentClassifier.IsProbableBot(userAgent),
        });
        await db.SaveChangesAsync(ct);
        return link.TargetUrl;
    }

    /// <summary>
    /// Sal muda por dia: permite contar visitantes únicos no dia sem conseguir
    /// rastrear a mesma pessoa entre dias, e sem guardar IP (LGPD: minimização).
    /// </summary>
    private string? VisitorHash(string? ip, string? ua, DateTimeOffset now)
    {
        if (ip is null) return null;
        var input = $"{app.Value.VisitorHashSalt}|{now:yyyyMMdd}|{ip}|{ua}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }
}
