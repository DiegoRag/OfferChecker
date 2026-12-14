using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ofertas.Api.Painel;
using Ofertas.Domain.Publishing;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.Api.Pages.Painel;

public sealed class HistoricoModel(AppDbContext db) : PainelPageModel
{
    public const int Limit = 100;

    [BindProperty(SupportsGet = true)] public PostStatus? Status { get; set; }
    public IReadOnlyList<Post> Posts { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var q = db.Posts.AsNoTracking()
            .Include(p => p.Channel)
            .Include(p => p.DealCandidate).ThenInclude(c => c!.Product)
            .AsQueryable();
        if (Status is { } s) q = q.Where(p => p.Status == s);
        Posts = await q.OrderByDescending(p => p.Id).Take(Limit).ToListAsync(ct);
    }
}
