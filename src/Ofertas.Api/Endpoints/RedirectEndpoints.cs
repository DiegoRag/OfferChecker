using Ofertas.Application.Tracking;

namespace Ofertas.Api.Endpoints;

public static class RedirectEndpoints
{
    public static void MapRedirect(this WebApplication app) =>
        app.MapGet("/r/{code}", async (string code, HttpContext http, ClickService clicks, CancellationToken ct) =>
        {
            if (code.Length is < 4 or > 16) return Results.NotFound();
            var target = await clicks.RegisterAsync(code, http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(), ct);
            if (target is null) return Results.NotFound();

            // 302 (não 301): navegador não pode cachear, senão o segundo clique não passa por aqui.
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            return Results.Redirect(target, permanent: false);
        })
        .WithName("Redirect")
        .WithSummary("Redirecionador público: registra o clique e manda para o link de afiliado.");
}
