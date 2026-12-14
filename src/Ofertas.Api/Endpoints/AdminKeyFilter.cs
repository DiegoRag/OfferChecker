using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Ofertas.Application.Abstractions;

namespace Ofertas.Api.Endpoints;

/// <summary>
/// Autenticação mínima de MVP: um único admin com chave em header.
/// Comparação em tempo constante. Para multiusuário, trocar por OIDC.
/// </summary>
public sealed class AdminKeyFilter(IOptions<AppOptions> app) : IEndpointFilter
{
    public const string Header = "X-Admin-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = app.Value.AdminApiKey;
        if (string.IsNullOrEmpty(expected))
            return Results.Problem("App:AdminApiKey não configurada; API admin desabilitada.", statusCode: 503);

        var provided = ctx.HttpContext.Request.Headers[Header].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected)))
            return Results.Unauthorized();

        return await next(ctx);
    }
}

public sealed class AdminKeySecurityTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["AdminKey"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = AdminKeyFilter.Header,
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("AdminKey", document)] = [] });
        return Task.CompletedTask;
    }
}
