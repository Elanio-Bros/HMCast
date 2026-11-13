using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Streaming;
using ErsatzTV.Infrastructure.Streaming;
using LanguageExt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests;

[TestFixture]
public class DependencyInjectionTests
{
    [Test]
    public void Host_WithDevelopmentScopeValidation_ShouldBuild_AndResolveSingletons()
    {
        string tempConfig = Path.Combine(Path.GetTempPath(), "hmcast_di_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempConfig);
        Environment.SetEnvironmentVariable("ETV_CONFIG_FOLDER", tempConfig);

        try
        {
            IHost host = Host.CreateDefaultBuilder()
                .UseEnvironment("Development")
                .ConfigureServices(services =>
                {
                    services.AddSingleton(new LoggingLevelSwitches());
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                    webBuilder.UseKestrel(options =>
                    {
                        options.ListenLocalhost(0);
                    });
                })
                .Build();

            host.ShouldNotBeNull();

            var preCache = host.Services.GetRequiredService<IChannelPreCacheService>();
            preCache.ShouldNotBeNull();

            var customPageRenderer = host.Services.GetRequiredService<ICustomPageRenderer>();
            customPageRenderer.ShouldNotBeNull();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ETV_CONFIG_FOLDER", null);
            if (Directory.Exists(tempConfig))
            {
                try { Directory.Delete(tempConfig, true); } catch { }
            }
        }
    }

    [Test]
    public void ServiceProviderOptions_ValidateScopesAndBuild_ShouldResolveSingletons()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Registrar dependências scoped
        services.AddScoped<IConfigElementRepository>(_ => Substitute.For<IConfigElementRepository>());
        services.AddScoped<IPlayoutCalendarEvaluator>(_ => Substitute.For<IPlayoutCalendarEvaluator>());

        // Registrar singletons que utilizam IServiceScopeFactory para consumir dependências scoped
        services.AddSingleton<IChannelPreCacheService, ChannelPreCacheService>();
        services.AddSingleton<ICustomPageRenderer, CustomPageRenderer>();

        var options = new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        };

        ServiceProvider serviceProvider = services.BuildServiceProvider(options);

        var preCache = serviceProvider.GetRequiredService<IChannelPreCacheService>();
        preCache.ShouldNotBeNull();

        var customPageRenderer = serviceProvider.GetRequiredService<ICustomPageRenderer>();
        customPageRenderer.ShouldNotBeNull();
    }

    [Test]
    public async Task CustomPageRenderer_Should_Resolve_IConfigElementRepository_Via_ScopeFactory()
    {
        var repo = Substitute.For<IConfigElementRepository>();
        repo.GetValue<string>(ConfigElementKey.BrowserPath, Arg.Any<CancellationToken>())
            .Returns(Option<string>.Some("C:\\custom_browser.exe"));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IConfigElementRepository>(_ => repo);
        services.AddSingleton<ICustomPageRenderer, CustomPageRenderer>();

        ServiceProvider serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var renderer = serviceProvider.GetRequiredService<ICustomPageRenderer>();
        renderer.ShouldNotBeNull();

        // Testar compute hash e consulta de status em memória
        var request = new CustomPageRenderRequest("<div>test</div>", "div { color: red; }", 0, 30, 1920, 1080);
        string hash = renderer.ComputeHash(request);
        hash.ShouldNotBeNullOrEmpty();
    }

    [Test]
    public async Task ChannelPreCacheService_Should_Resolve_IPlayoutCalendarEvaluator_Via_ScopeFactory()
    {
        var calendarEvaluator = Substitute.For<IPlayoutCalendarEvaluator>();
        var channelRepo = Substitute.For<IChannelRepository>();

        var channel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "10.1",
            IdleBehavior = ChannelIdleBehavior.PreCache,
            IsEnabled = true,
            Playouts = new List<Playout>()
        };
        channelRepo.GetByNumber("10.1").Returns(Option<Channel>.Some(channel));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IChannelRepository>(_ => channelRepo);
        services.AddScoped<IPlayoutCalendarEvaluator>(_ => calendarEvaluator);
        services.AddSingleton<IChannelPreCacheService, ChannelPreCacheService>();

        ServiceProvider serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        var preCache = serviceProvider.GetRequiredService<IChannelPreCacheService>();
        preCache.ShouldNotBeNull();

        await preCache.WarmupChannel("10.1", CancellationToken.None);

        calendarEvaluator.Received(1).SelectActivePlayout(Arg.Any<List<Playout>>(), Arg.Any<DateTimeOffset>());
    }
}
