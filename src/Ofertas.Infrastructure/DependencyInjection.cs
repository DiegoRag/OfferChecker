using Anthropic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ofertas.Application;
using Ofertas.Application.Abstractions;
using Ofertas.Application.Metrics;
using Ofertas.Infrastructure.Llm;
using Ofertas.Infrastructure.Manual;
using Ofertas.Infrastructure.Persistence;
using Ofertas.Infrastructure.Shopee;
using Ofertas.Infrastructure.Telegram;

namespace Ofertas.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddApplication();

        services.Configure<AppOptions>(config.GetSection(AppOptions.Section));
        services.Configure<ApprovalOptions>(config.GetSection(ApprovalOptions.Section));
        services.Configure<PublishingOptions>(config.GetSection(PublishingOptions.Section));
        services.Configure<LlmOptions>(config.GetSection(LlmOptions.Section));
        services.Configure<TelegramOptions>(config.GetSection(TelegramOptions.Section));
        services.Configure<ShopeeOptions>(config.GetSection(ShopeeOptions.Section));

        // Banco
        var cs = config.GetConnectionString("SqlServer") ?? throw new InvalidOperationException("ConnectionStrings:SqlServer ausente.");
        services.AddSingleton(new SqlConnectionFactory(cs));
        services.AddDbContext<AppDbContext>(o => o
            .UseSqlServer(cs)
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IPriceHistoryStore, PriceHistoryStore>();
        services.AddScoped<IOutboxStore, OutboxStore>();
        services.AddScoped<IMetricsQueries, MetricsQueries>();
        services.AddSingleton<MigrationRunner>();

        // Links e fontes de preço. Manual sempre; Shopee só com conta configurada.
        services.AddSingleton<IAffiliateLinkGenerator, ManualLinkGenerator>();
        if (config.GetValue<bool>($"{ShopeeOptions.Section}:Enabled"))
        {
            services.AddHttpClient<ShopeeAffiliateClient>().RemoveAllLoggers();
            services.AddScoped<IPriceSource, ShopeePriceSource>();
            services.AddScoped<IAffiliateLinkGenerator, ShopeeLinkGenerator>();
        }

        // Telegram. RemoveAllLoggers: o token vai na URL e o log padrão do HttpClient a registraria.
        services.AddHttpClient<TelegramBotClient>(c => c.Timeout = TimeSpan.FromSeconds(45)).RemoveAllLoggers();
        services.AddScoped<IChannelPublisher>(sp => sp.GetRequiredService<TelegramBotClient>());
        if (config.GetValue<bool>($"{TelegramOptions.Section}:Enabled"))
            services.AddScoped<IApprovalNotifier, TelegramApprovalNotifier>();
        else
            services.AddSingleton<IApprovalNotifier, NullApprovalNotifier>();

        // LLM. A chave vem de ANTHROPIC_API_KEY (lida pelo SDK); nunca de appsettings.
        if (config.GetValue<bool>($"{LlmOptions.Section}:Enabled"))
        {
            services.AddSingleton(_ => new AnthropicClient());
            services.AddScoped<ILlmClient, ClaudeHookClient>();
        }
        else
        {
            services.AddSingleton<ILlmClient, DisabledLlmClient>();
        }

        return services;
    }
}
