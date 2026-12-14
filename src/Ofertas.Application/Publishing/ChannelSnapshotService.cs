using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Publishing;

/// <summary>Membros por canal ao longo do tempo: o denominador possível, já que a Bot API não dá visualizações.</summary>
public sealed class ChannelSnapshotService(IAppDbContext db, IChannelPublisher publisher, TimeProvider clock, ILogger<ChannelSnapshotService> log)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var channels = await db.Channels.Where(c => c.IsActive && c.Platform == Platforms.Telegram).ToListAsync(ct);
        var count = 0;
        foreach (var ch in channels)
        {
            var members = await publisher.GetMemberCountAsync(ch, ct);
            if (members is null) { log.LogWarning("Sem contagem de membros para {Channel}", ch.Name); continue; }
            db.ChannelSnapshots.Add(new ChannelSnapshot { ChannelId = ch.Id, CapturedAt = clock.GetUtcNow(), MemberCount = members.Value });
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }
}
