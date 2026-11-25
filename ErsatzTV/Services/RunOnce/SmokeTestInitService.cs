using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Rendering;
using ErsatzTV.Infrastructure.Data;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErsatzTV.Services.RunOnce;

public class SmokeTestInitService(
    IServiceScopeFactory serviceScopeFactory,
    SystemStartup systemStartup,
    ILogger<SmokeTestInitService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string smokeMediaDir = Environment.GetEnvironmentVariable("ETV_SMOKE_MEDIA_DIR");
        if (string.IsNullOrWhiteSpace(smokeMediaDir))
        {
            return;
        }

        logger.LogInformation("Smoke test environment detected (ETV_SMOKE_MEDIA_DIR={Dir}); awaiting database readiness...", smokeMediaDir);
        await systemStartup.WaitForDatabase(stoppingToken);
        await systemStartup.WaitForDatabaseCleaned(stoppingToken);
        await systemStartup.WaitForSearchIndex(stoppingToken);

        // Aguarda estabilização defensiva para evitar qualquer contenção de inicialização do SQLite
        await Task.Delay(1000, stoppingToken);

        try
        {
            using IServiceScope scope = serviceScopeFactory.CreateScope();
            await using TvContext dbContext = scope.ServiceProvider.GetRequiredService<TvContext>();
            IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            IScreenLayoutPngRenderer pngRenderer = scope.ServiceProvider.GetRequiredService<IScreenLayoutPngRenderer>();

            logger.LogInformation("Seeding smoke test channels 1, 2, 3, 4 into database...");
            await SmokeTestDbSeeder.SeedSmokeTestChannels(dbContext, smokeMediaDir, pngRenderer, stoppingToken);

            logger.LogInformation("Syncing Next playouts for smoke test channels...");
            await mediator.Send(new SyncNextPlayout("1"), stoppingToken);
            await mediator.Send(new SyncNextPlayout("2"), stoppingToken);
            await mediator.Send(new SyncNextPlayout("3"), stoppingToken);
            await mediator.Send(new SyncNextPlayout("4"), stoppingToken);
            await mediator.Send(new SyncNextPlayout("5"), stoppingToken);
            await mediator.Send(new SyncNextPlayout("7"), stoppingToken);

            logger.LogInformation("Smoke test channels successfully seeded and synced for Next engine!");
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Error while initializing smoke test channels and syncing playouts");
        }
    }
}
