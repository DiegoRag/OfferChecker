using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ofertas.Api.Painel;
using Ofertas.Application.Deals;
using Ofertas.Application.Posts;
using Ofertas.Domain.Publishing;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.Api.Pages.Painel;

/// <summary>
/// Fila de aprovação. Todas as ações chamam o mesmo ApprovalService usado pela API REST
/// e pelos botões do Telegram: o painel não tem regra própria.
/// </summary>
public sealed class IndexModel(AppDbContext db, ApprovalService approval, DealDetectionService detection, DraftService drafts)
    : PainelPageModel
{
    public IReadOnlyList<Post> Pending { get; private set; } = [];
    public IReadOnlyList<Post> AwaitingManual { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Pending = await Query().Where(p => p.Status == PostStatus.PendingApproval).OrderBy(p => p.Id).ToListAsync(ct);
        AwaitingManual = await Query()
            .Where(p => p.Status == PostStatus.Approved && p.Channel!.Platform == Platforms.WhatsAppManual)
            .OrderBy(p => p.ApprovedAt)
            .ToListAsync(ct);
    }

    public async Task<IActionResult> OnPostApproveAsync(long id, CancellationToken ct) =>
        RedirectWithResult(id, await approval.ApproveAsync(id, Approver, ct));

    public async Task<IActionResult> OnPostRejectAsync(long id, string? reason, CancellationToken ct) =>
        RedirectWithResult(id, await approval.RejectAsync(id, Approver, string.IsNullOrWhiteSpace(reason) ? "rejeitado no painel" : reason.Trim(), ct));

    public async Task<IActionResult> OnPostHookAsync(long id, string? hook, CancellationToken ct) =>
        RedirectWithResult(id, await approval.EditHookAsync(id, hook ?? "", ct));

    public async Task<IActionResult> OnPostPublishedAsync(long id, CancellationToken ct) =>
        RedirectWithResult(id, await approval.MarkPublishedManuallyAsync(id, ct));

    public async Task<IActionResult> OnPostDetectAsync(CancellationToken ct)
    {
        var s = await detection.RunAsync(ct);
        return RedirectWithFlash($"Detecção: {s.Accepted} aceita(s), {s.Rejected} rejeitada(s), {s.Skipped} já avaliada(s) hoje.");
    }

    public async Task<IActionResult> OnPostDraftAsync(CancellationToken ct) =>
        RedirectWithFlash($"{await drafts.RunAsync(ct)} rascunho(s) criado(s).");

    private IQueryable<Post> Query() => db.Posts.AsNoTracking()
        .Include(p => p.Channel)
        .Include(p => p.AffiliateLink)
        .Include(p => p.DealCandidate).ThenInclude(c => c!.Product).ThenInclude(pr => pr!.Niche);
}
