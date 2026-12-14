using Microsoft.AspNetCore.Mvc;
using Ofertas.Api.Painel;
using Ofertas.Application.Metrics;

namespace Ofertas.Api.Pages.Painel;

public sealed class MetricasModel(IMetricsQueries metrics, TimeProvider clock) : PainelPageModel
{
    [BindProperty(SupportsGet = true)] public int Days { get; set; } = 30;
    public IReadOnlyList<PostMetrics> Posts { get; private set; } = [];
    public IReadOnlyList<NicheHourMetrics> ByNicheHour { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Days = Math.Clamp(Days, 1, 365);
        var to = clock.GetUtcNow().AddMinutes(1);
        var from = to.AddDays(-Days);
        Posts = await metrics.PostsAsync(from, to, ct);
        ByNicheHour = await metrics.ByNicheAndHourAsync(from, to, ct);
    }
}
