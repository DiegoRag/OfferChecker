using Microsoft.Extensions.DependencyInjection;
using Ofertas.Application.Deals;
using Ofertas.Application.Posts;
using Ofertas.Application.Pricing;
using Ofertas.Application.Publishing;
using Ofertas.Application.Tracking;

namespace Ofertas.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<PublishRateLimiter>();
        services.AddScoped<PriceIngestionService>();
        services.AddScoped<DealDetectionService>();
        services.AddScoped<DraftService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<PublisherService>();
        services.AddScoped<ChannelSnapshotService>();
        services.AddScoped<ClickService>();
        return services;
    }
}
