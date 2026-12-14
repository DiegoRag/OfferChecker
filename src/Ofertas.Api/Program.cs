using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.WebEncoders;
using Ofertas.Api.Endpoints;
using Ofertas.Api.Painel;
using Ofertas.Infrastructure;
using Ofertas.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<AdminKeySecurityTransformer>());
builder.Services.AddProblemDetails();
// Enums como texto ("PendingApproval"), não número: a API é lida por humanos no Swagger.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// ---------- Painel (Razor Pages) ----------
// Login por cookie com a mesma chave de admin da API. A API REST continua no header X-Admin-Key.
builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/Painel");
    o.Conventions.AllowAnonymousToPage("/Painel/Login");
});
builder.Services.Configure<RouteOptions>(o => o.LowercaseUrls = true);
// HTML legível em português ("preço", não "pre&#xE7;o"). Continua escapando o que é perigoso.
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/painel/login";
        o.AccessDeniedPath = "/painel/login";
        o.Cookie.Name = "ofertas_painel";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // em produção, servir só por HTTPS
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<LoginThrottle>();

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
    await app.Services.GetRequiredService<MigrationRunner>().RunAsync();

app.UseExceptionHandler();

// Painel: não pode ser embutido em iframe (os botões de aprovar seriam alvo de clickjacking) nem cacheado.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/painel"))
    {
        ctx.Response.Headers.XFrameOptions = "DENY";
        ctx.Response.Headers.XContentTypeOptions = "nosniff";
        ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
        ctx.Response.Headers.CacheControl = "no-store";
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Ofertas API"));

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();
app.MapGet("/", () => Results.Redirect("/painel")).ExcludeFromDescription();
app.MapRedirect();
app.MapAdmin();
app.MapRazorPages();

app.Run();

public partial class Program;
