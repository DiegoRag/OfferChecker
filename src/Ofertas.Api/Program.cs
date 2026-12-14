using Ofertas.Api.Endpoints;
using Ofertas.Infrastructure;
using Ofertas.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<AdminKeySecurityTransformer>());
builder.Services.AddProblemDetails();
// Enums como texto ("PendingApproval"), não número: a API é lida por humanos no Swagger.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
    await app.Services.GetRequiredService<MigrationRunner>().RunAsync();

app.UseExceptionHandler();
app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Ofertas API"));

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();
app.MapRedirect();
app.MapAdmin();

app.Run();

public partial class Program;
