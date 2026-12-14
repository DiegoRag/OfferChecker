using Ofertas.Infrastructure;
using Ofertas.Infrastructure.Persistence;
using Ofertas.Infrastructure.Telegram;
using Ofertas.Worker.Jobs;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.Configure<JobOptions>(builder.Configuration.GetSection(JobOptions.Section));

builder.Services.AddHostedService<CollectPricesJob>();
builder.Services.AddHostedService<DealPipelineJob>();
if (builder.Configuration.GetValue<bool>("Telegram:Enabled"))
{
    builder.Services.AddHostedService<ChannelSnapshotJob>();
    builder.Services.AddHostedService<PublishJob>();
    builder.Services.AddHostedService<TelegramApprovalPoller>();
}

var host = builder.Build();
await host.Services.GetRequiredService<MigrationRunner>().RunAsync();
host.Run();
