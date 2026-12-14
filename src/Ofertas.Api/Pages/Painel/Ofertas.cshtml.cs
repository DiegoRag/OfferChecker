using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ofertas.Api.Painel;
using Ofertas.Domain.Deals;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.Api.Pages.Painel;

/// <summary>Candidatos avaliados, inclusive rejeitados: responde "por que esse produto não foi postado?".</summary>
public sealed class OfertasModel(AppDbContext db) : PainelPageModel
{
    public const int Limit = 100;

    [BindProperty(SupportsGet = true)] public DealCandidateStatus? Status { get; set; }
    public IReadOnlyList<DealCandidate> Candidates { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var q = db.DealCandidates.AsNoTracking().Include(c => c.Product).AsQueryable();
        if (Status is { } s) q = q.Where(c => c.Status == s);
        Candidates = await q.OrderByDescending(c => c.Id).Take(Limit).ToListAsync(ct);
    }
}
