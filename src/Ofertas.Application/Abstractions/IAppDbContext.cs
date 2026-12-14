using Microsoft.EntityFrameworkCore;
using Ofertas.Domain.Catalog;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Niche> Niches { get; }
    DbSet<Product> Products { get; }
    DbSet<PriceObservation> PriceObservations { get; }
    DbSet<PriceDaily> PriceDaily { get; }
    DbSet<DealRule> DealRules { get; }
    DbSet<DealCandidate> DealCandidates { get; }
    DbSet<Channel> Channels { get; }
    DbSet<Post> Posts { get; }
    DbSet<AffiliateLink> AffiliateLinks { get; }
    DbSet<Click> Clicks { get; }
    DbSet<ChannelSnapshot> ChannelSnapshots { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
