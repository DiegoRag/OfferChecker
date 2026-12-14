using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Catalog;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Publishing;

namespace Ofertas.Infrastructure.Persistence;

/// <summary>
/// O schema é dono das migrations SQL (Persistence/Migrations); o EF só mapeia.
/// Motivo: particionamento, índices parciais e funções PL/pgSQL ficam explícitos e revisáveis.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<Niche> Niches => Set<Niche>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<PriceObservation> PriceObservations => Set<PriceObservation>();
    public DbSet<PriceDaily> PriceDaily => Set<PriceDaily>();
    public DbSet<DealRule> DealRules => Set<DealRule>();
    public DbSet<DealCandidate> DealCandidates => Set<DealCandidate>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<AffiliateLink> AffiliateLinks => Set<AffiliateLink>();
    public DbSet<Click> Clicks => Set<Click>();
    public DbSet<ChannelSnapshot> ChannelSnapshots => Set<ChannelSnapshot>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Niche>().ToTable("niche");
        b.Entity<Product>(e =>
        {
            e.ToTable("product");
            e.HasOne(p => p.Niche).WithMany().HasForeignKey(p => p.NicheId);
            e.Property(p => p.CreatedAt).HasDefaultValueSql("sysdatetimeoffset()");
        });
        b.Entity<PriceObservation>(e => { e.ToTable("price_observation"); e.HasKey(o => new { o.ProductId, o.ObservedAt }); });
        b.Entity<PriceDaily>(e => { e.ToTable("price_daily"); e.HasKey(d => new { d.ProductId, d.Day }); });
        b.Entity<DealRule>(e =>
        {
            e.ToTable("deal_rule");
            e.Property(r => r.InflationPolicy).HasConversion(new SnakeEnumConverter<InflationPolicy>());
            e.Property(r => r.MinDiscountPct).HasPrecision(5, 2);
            e.Property(r => r.InflationThresholdPct).HasPrecision(5, 2);
        });
        b.Entity<DealCandidate>(e =>
        {
            e.ToTable("deal_candidate");
            e.Property(c => c.RealDiscountPct).HasPrecision(6, 2);
            e.Property(c => c.ClaimedDiscountPct).HasPrecision(6, 2);
            // A convenção snake_case não separa dígitos ("median30cents"); nomes explícitos.
            e.Property(c => c.Median30Cents).HasColumnName("median30_cents");
            e.Property(c => c.Median90Cents).HasColumnName("median90_cents");
            e.Property(c => c.Min90Cents).HasColumnName("min90_cents");
            e.Property(c => c.LowestIn90Days).HasColumnName("lowest_in90_days");
            e.Property(c => c.Status).HasConversion(new SnakeEnumConverter<DealCandidateStatus>());
            e.Property(c => c.RejectionReason).HasConversion(new SnakeEnumConverter<RejectionReason>());
            e.HasOne(c => c.Product).WithMany().HasForeignKey(c => c.ProductId);
        });
        b.Entity<Channel>().ToTable("channel");
        b.Entity<Post>(e =>
        {
            e.ToTable("post");
            e.Property(p => p.Status).HasConversion(new SnakeEnumConverter<PostStatus>());
            e.HasOne(p => p.DealCandidate).WithMany().HasForeignKey(p => p.DealCandidateId);
            e.HasOne(p => p.Channel).WithMany().HasForeignKey(p => p.ChannelId);
            e.HasOne(p => p.AffiliateLink).WithOne().HasForeignKey<AffiliateLink>(l => l.PostId);
        });
        // string[] vira array JSON em nvarchar (coleção primitiva do EF Core).
        b.Entity<AffiliateLink>().ToTable("affiliate_link");
        b.Entity<Click>().ToTable("click");
        b.Entity<ChannelSnapshot>(e => { e.ToTable("channel_snapshot"); e.HasKey(s => new { s.ChannelId, s.CapturedAt }); });
        b.Entity<OutboxMessage>().ToTable("outbox_message");
    }
}

/// <summary>PendingApproval ⇄ "pending_approval", como nos CHECKs do SQL.</summary>
public sealed partial class SnakeEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
    v => ToSnake(v.ToString()),
    v => Enum.Parse<TEnum>(v.Replace("_", ""), true))
    where TEnum : struct, Enum
{
    private static string ToSnake(string s) => Upper().Replace(s, "_$1").TrimStart('_').ToLowerInvariant();

    [GeneratedRegex("([A-Z])")]
    private static partial Regex Upper();
}
