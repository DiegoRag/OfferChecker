using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Application.Deals;
using Ofertas.Application.Posts;
using Ofertas.Application.Pricing;
using Ofertas.Application.Publishing;

namespace Ofertas.Worker.Jobs;

public sealed class JobOptions
{
    public const string Section = "Jobs";
    public int CollectEveryMinutes { get; set; } = 360;
    public int DealPipelineEveryMinutes { get; set; } = 60;
    public int PublishEverySeconds { get; set; } = 5;
    public int SnapshotEveryMinutes { get; set; } = 720;
}

/// <summary>Coleta preços nas APIs oficiais. 6/6 h é suficiente para mediana diária e poupa cota.</summary>
public sealed class CollectPricesJob(IServiceScopeFactory s, IOptions<JobOptions> o, ILogger<CollectPricesJob> l) : PeriodicJob(s, l)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(o.Value.CollectEveryMinutes);
    protected override Task RunAsync(IServiceProvider sp, CancellationToken ct) => sp.GetRequiredService<PriceIngestionService>().CollectAllAsync(ct);
}

/// <summary>Garante partições → detecta ofertas → gera rascunhos para aprovação.</summary>
public sealed class DealPipelineJob(IServiceScopeFactory s, IOptions<JobOptions> o, ILogger<DealPipelineJob> l) : PeriodicJob(s, l)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(o.Value.DealPipelineEveryMinutes);
    protected override TimeSpan InitialDelay => TimeSpan.FromSeconds(30);

    protected override async Task RunAsync(IServiceProvider sp, CancellationToken ct)
    {
        await sp.GetRequiredService<IPriceHistoryStore>().EnsurePartitionsAsync(2, ct);
        await sp.GetRequiredService<DealDetectionService>().RunAsync(ct);
        await sp.GetRequiredService<DraftService>().RunAsync(ct);
    }
}

public sealed class PublishJob(IServiceScopeFactory s, IOptions<JobOptions> o, ILogger<PublishJob> l) : PeriodicJob(s, l)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(o.Value.PublishEverySeconds);
    protected override Task RunAsync(IServiceProvider sp, CancellationToken ct) => sp.GetRequiredService<PublisherService>().RunOnceAsync(ct);
}

public sealed class ChannelSnapshotJob(IServiceScopeFactory s, IOptions<JobOptions> o, ILogger<ChannelSnapshotJob> l) : PeriodicJob(s, l)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(o.Value.SnapshotEveryMinutes);
    protected override Task RunAsync(IServiceProvider sp, CancellationToken ct) => sp.GetRequiredService<ChannelSnapshotService>().RunAsync(ct);
}
