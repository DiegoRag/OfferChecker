using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Ofertas.Api.Painel;
using Ofertas.Application.Abstractions;

namespace Ofertas.Api.Pages.Painel;

public sealed class LoginModel(IOptions<AppOptions> app, LoginThrottle throttle, ILogger<LoginModel> log) : PageModel
{
    [BindProperty] public string Key { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; private set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
        if (throttle.IsLocked(ip, out var wait))
        {
            Error = $"Muitas tentativas erradas. Tente de novo em {Math.Ceiling(wait.TotalMinutes)} min.";
            return Page();
        }

        if (string.IsNullOrEmpty(app.Value.AdminApiKey))
        {
            Error = "App:AdminApiKey não está configurada: o painel fica desabilitado.";
            return Page();
        }

        if (!AdminKey.Matches(app.Value.AdminApiKey, Key))
        {
            throttle.RegisterFailure(ip);
            log.LogWarning("Login do painel recusado para {Ip}", ip);
            Error = "Chave inválida.";
            return Page();
        }

        throttle.Reset(ip);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

        // Só redireciona para dentro do próprio site (evita open redirect via ReturnUrl).
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/painel");
    }
}
