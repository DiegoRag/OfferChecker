using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Ofertas.Application.Posts;

namespace Ofertas.Api.Painel;

/// <summary>Base das páginas do painel: mensagens de retorno (padrão Post/Redirect/Get) via TempData.</summary>
public abstract class PainelPageModel : PageModel
{
    public const string FlashKey = "Flash";
    public const string FlashErrorKey = "FlashError";

    protected string Approver => $"painel:{User.Identity?.Name ?? "admin"}";

    protected IActionResult RedirectWithFlash(string message, bool error = false)
    {
        TempData[FlashKey] = message;
        TempData[FlashErrorKey] = error;
        return RedirectToPage();
    }

    protected IActionResult RedirectWithResult(long postId, ApprovalResult result) =>
        RedirectWithFlash($"Post #{postId}: {result.Message}", !result.Succeeded);
}
