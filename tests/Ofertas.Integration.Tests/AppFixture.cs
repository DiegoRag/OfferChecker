using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Ofertas.Application.Abstractions;
using Ofertas.Api.Painel;
using Ofertas.Application.Publishing;
using Ofertas.Domain.Publishing;
using Testcontainers.MsSql;

namespace Ofertas.Integration.Tests;

/// <summary>Um SQL Server real por execução (Testcontainers) e a API em memória (WebApplicationFactory).</summary>
public sealed class AppFixture : IAsyncLifetime
{
    public const string AdminKey = "test-admin-key";

    private readonly MsSqlContainer _db = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    // 15h UTC = meio-dia em São Paulo: longe da virada do dia local.
    public TestClock Clock { get; } = new(Start);
    public static readonly DateTimeOffset Start = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
    public FakePublisher Publisher { get; } = new();
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    // O container sobe só com o master; o MigrationRunner cria o banco "ofertas".
    public string ConnectionString => new SqlConnectionStringBuilder(_db.GetConnectionString()) { InitialCatalog = "ofertas" }.ConnectionString;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:SqlServer", ConnectionString);
            b.UseSetting("App:AdminApiKey", AdminKey);
            b.UseSetting("App:VisitorHashSalt", "test-salt");
            b.UseSetting("App:PublicBaseUrl", "https://ofertas.test");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(Clock);
                s.AddSingleton<IChannelPublisher>(Publisher);
            });
        });
        _ = Factory.Server; // sobe o host → roda migrations
    }

    public async Task ResetAsync()
    {
        Publisher.Reset();
        Clock.Set(Start);
        Factory.Services.GetRequiredService<PublishRateLimiter>().Clear();
        Factory.Services.GetRequiredService<LoginThrottle>().Clear();
        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        // SQL Server não faz TRUNCATE em tabela referenciada por FK: DELETE na ordem das dependências.
        // A regra padrão fica (só volta aos valores padrão); os testes não dependem de valores de identity.
        await using var cmd = new SqlCommand("""
            delete from click; delete from affiliate_link; delete from outbox_message; delete from post;
            delete from channel_snapshot; delete from channel; delete from deal_candidate;
            delete from deal_rule where niche_id is not null;
            delete from price_daily; delete from price_observation; delete from product; delete from niche;
            update deal_rule set min_discount_pct = 15, reference_window_days = 90, exclude_recent_days = 14,
                   min_history_days = 21, inflation_threshold_pct = 20, inflation_policy = 'flag_only', is_active = 1;
            """, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public HttpClient AdminClient()
    {
        var c = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Add("X-Admin-Key", AdminKey);
        return c;
    }

    public async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> f)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await f(scope.ServiceProvider);
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _db.DisposeAsync();
    }
}

/// <summary>Relógio controlável que, ao contrário do FakeTimeProvider, pode voltar (reset entre testes).</summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Set(DateTimeOffset now) => _now = now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Publicador falso com fila de respostas programáveis.</summary>
public sealed class FakePublisher : IChannelPublisher
{
    private readonly Queue<SendResult> _next = new();
    private int _id = 1000;
    public List<(string ChatId, string Text)> Sent { get; } = [];
    public int MemberCount { get; set; } = 2000;

    public void Enqueue(SendResult r) => _next.Enqueue(r);
    public void Reset() { _next.Clear(); Sent.Clear(); MemberCount = 2000; }

    public Task<SendResult> SendAsync(Channel channel, string text, CancellationToken ct)
    {
        var r = _next.Count > 0 ? _next.Dequeue() : new SendResult.Ok((++_id).ToString());
        if (r is SendResult.Ok) Sent.Add((channel.ExternalChatId!, text));
        return Task.FromResult(r);
    }

    public Task<int?> GetMemberCountAsync(Channel channel, CancellationToken ct) => Task.FromResult<int?>(MemberCount);
}

[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<AppFixture>
{
    public const string Name = "app";
}
