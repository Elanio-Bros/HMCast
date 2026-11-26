using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Locking;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Scheduling;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IO;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using Testably.Abstractions;

namespace ErsatzTV.Tests.Infrastructure;

[TestFixture]
public class InfrastructureModuleTests
{
    [Test]
    public void AddInfrastructureServices_ShouldRegisterAndResolveKeyInfrastructureServices()
    {
        var services = new ServiceCollection();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["provider"] = "Sqlite"
            })
            .Build();

        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton(Substitute.For<IMediator>());
        services.AddSingleton<IFileSystem, RealFileSystem>();
        services.AddSingleton<RecyclableMemoryStreamManager>();
        services.AddSingleton(TimeProvider.System);

        bool sqliteConfigured = false;
        services.AddInfrastructureServices(
            configuration,
            "3.0-test",
            (options, _) =>
            {
                sqliteConfigured = true;
                options.UseSqlite("Data Source=:memory:");
            },
            (_, _) => { });

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IDbContextFactory<TvContext>>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IChannelRepository>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IPlayoutRepository>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IFallbackPlayoutService>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IDynamicPlayoutItemService>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IPlayoutItemConverter>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IFFmpegSegmenterService>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IEntityLocker>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<ISearchIndex>().ShouldNotBeNull();

        sqliteConfigured.ShouldBeTrue();
    }
}
