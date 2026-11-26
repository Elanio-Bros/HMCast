using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Configuration;
using ErsatzTV.Application.Health;
using ErsatzTV.Application.Libraries;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Application.ScreenLayouts.Queries;
using ErsatzTV.Controllers.Api;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Health;
using ErsatzTV.Serialization;
using LanguageExt;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using NUnit.Framework;
using Serilog;
using Shouldly;

namespace ErsatzTV.Tests.Controllers;

[TestFixture]
public class ApiHeadlessAndEndpointsTests
{
    [Test]
    public void IsApiOnlyArgs_ShouldDetectFlag_CaseInsensitive()
    {
        Program.IsApiOnlyArgs(["--api-only"]).ShouldBeTrue();
        Program.IsApiOnlyArgs(["--urls", "http://localhost:8409", "--API-ONLY"]).ShouldBeTrue();
        Program.IsApiOnlyArgs([]).ShouldBeFalse();
        Program.IsApiOnlyArgs(["--urls", "http://localhost:8409"]).ShouldBeFalse();
        Program.IsApiOnlyArgs(null!).ShouldBeFalse();
    }

    [Test]
    public async Task HealthController_GetHealth_ShouldReturnTypedStatusDto()
    {
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<GetSystemHealthStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(new SystemHealthStatusViewModel(true, true, null));

        var controller = new HealthController(mediator);
        ActionResult<HealthController.HealthStatusResponse> result =
            await controller.GetHealth(CancellationToken.None);

        var ok = result.Result.ShouldBeOfType<OkObjectResult>();
        var dto = ok.Value.ShouldBeOfType<HealthController.HealthStatusResponse>();
        dto.IsDatabaseReady.ShouldBeTrue();
        dto.IsSearchIndexReady.ShouldBeTrue();
        dto.Status.ShouldBe("healthy");
    }

    [Test]
    public async Task HealthController_GetHealthChecks_ShouldMapToDtoWithoutLanguageExtOption()
    {
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<GetAllHealthCheckResults>(), Arg.Any<CancellationToken>())
            .Returns([
                new HealthCheckResult(
                    "FFmpeg",
                    HealthCheckStatus.Pass,
                    "OK",
                    "OK",
                    Option<HealthCheckLink>.None)
            ]);

        var controller = new HealthController(mediator);
        ActionResult<List<HealthController.HealthCheckItemResponse>> result =
            await controller.GetHealthChecks(false, CancellationToken.None);

        var ok = result.Result.ShouldBeOfType<OkObjectResult>();
        var items = ok.Value.ShouldBeOfType<List<HealthController.HealthCheckItemResponse>>();
        items.Count.ShouldBe(1);
        items[0].Title.ShouldBe("FFmpeg");
        items[0].Status.ShouldBe("Pass");
    }

    [Test]
    public async Task PlayoutController_GetPaged_And_UpdateEnabled_ShouldUseMediator()
    {
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<GetPagedPlayouts>(), Arg.Any<CancellationToken>())
            .Returns(new PagedPlayoutsViewModel(1, []));
        mediator.Send(Arg.Any<UpdatePlayoutEnabledStatus>(), Arg.Any<CancellationToken>())
            .Returns(Either<BaseError, LanguageExt.Unit>.Right(LanguageExt.Unit.Default));

        var controller = new PlayoutController(mediator);

        ActionResult<PlayoutController.PagedPlayoutsResponse> paged =
            await controller.GetPaged("news", 1, 20, CancellationToken.None);
        var okPaged = paged.Result.ShouldBeOfType<OkObjectResult>();
        okPaged.Value.ShouldBeOfType<PlayoutController.PagedPlayoutsResponse>().TotalCount.ShouldBe(1);

        IActionResult updated = await controller.UpdateEnabled(
            5,
            new PlayoutController.UpdatePlayoutEnabledRequest(true),
            CancellationToken.None);
        updated.ShouldBeOfType<OkObjectResult>();
    }

    [Test]
    public async Task ScreenLayoutAndSettingsAndLibrariesControllers_ShouldReturnTypedDtos()
    {
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<GetAllScreenLayouts>(), Arg.Any<CancellationToken>())
            .Returns([new ScreenLayoutViewModel(1, "Principal", "16:9")]);
        mediator.Send(Arg.Any<GetPlayoutSettings>(), Arg.Any<CancellationToken>())
            .Returns(new PlayoutSettingsViewModel { DaysToBuild = 2 });
        mediator.Send(Arg.Any<GetConfiguredLibraries>(), Arg.Any<CancellationToken>())
            .Returns([new LibraryViewModel("Local", 1, "Filmes", LibraryMediaKind.Movies, 1, "Local")]);

        var layoutController = new ScreenLayoutController(mediator);
        var layouts = (await layoutController.GetAll(CancellationToken.None))
            .Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<List<ScreenLayoutViewModel>>();
        layouts.Count.ShouldBe(1);

        var settingsController = new SettingsController(mediator);
        var playoutSettings = (await settingsController.GetPlayoutSettings(CancellationToken.None))
            .Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<PlayoutSettingsViewModel>();
        playoutSettings.DaysToBuild.ShouldBe(2);

        var librariesController = new LibrariesController(
            Substitute.For<ErsatzTV.Core.Interfaces.Repositories.ITelevisionRepository>(),
            mediator);
        var libraries = (await librariesController.GetLibraries(CancellationToken.None))
            .Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<List<LibraryViewModel>>();
        libraries.Count.ShouldBe(1);
    }

    [Test]
    public void OpenApiDtos_ShouldExportJsonSchema_WithoutDepthOrConverterErrors()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };
        options.Converters.Add(new OptionJsonConverterFactory());

        Type[] dtoTypes =
        [
            typeof(PagedChannelTimelineViewModel),
            typeof(CreateChannel),
            typeof(UpdateChannel),
            typeof(PlayoutController.PagedPlayoutsResponse),
            typeof(ScreenLayoutViewModel),
            typeof(PlayoutSettingsViewModel),
            typeof(XmltvSettingsViewModel),
            typeof(LoggingSettingsViewModel),
            typeof(LibraryViewModel),
            typeof(HealthController.HealthStatusResponse),
            typeof(List<HealthController.HealthCheckItemResponse>)
        ];

        var failures = new List<string>();
        foreach (Type t in dtoTypes)
        {
            try
            {
                options.GetJsonSchemaAsNode(t);
            }
            catch (Exception ex)
            {
                failures.Add($"{t.Name}: {ex.GetType().Name} - {ex.Message}");
            }
        }

        failures.ShouldBeEmpty();
    }

    [Test]
    public async Task ApiOnlyHost_ShouldServeOpenApiAndHealth_AndReturn404ForRoot()
    {
        string tempConfig = Path.Combine(Path.GetTempPath(), "hmcast_apionly_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempConfig);
        Environment.SetEnvironmentVariable("ETV_CONFIG_FOLDER", tempConfig);
        int previousUiPort = ErsatzTV.Core.Settings.UiPort;

        try
        {
            using IHost host = Program.CreateHostBuilder(["--api-only"])
                .ConfigureWebHost(webBuilder =>
                {
                    webBuilder.UseEnvironment(Environments.Production);
                    webBuilder.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
                })
                .Build();

            await host.StartAsync();

            IServerAddressesFeature? addresses =
                host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            string baseAddress = addresses!.Addresses.Last(a => a.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase));
            ErsatzTV.Core.Settings.UiPort = new Uri(baseAddress).Port;
            using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

            HttpResponseMessage rootResponse = await client.GetAsync("/");
            rootResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

            HttpResponseMessage openApiResponse = await client.GetAsync("/openapi/v1.json");
            openApiResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            string openApiJson = await openApiResponse.Content.ReadAsStringAsync();
            openApiJson.ShouldContain("/api/health");

            HttpResponseMessage healthResponse = await client.GetAsync("/api/health");
            healthResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

            HttpResponseMessage protectedApiResponse = await client.GetAsync("/api/channels");
            protectedApiResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            await host.StopAsync();
        }
        finally
        {
            ErsatzTV.Core.Settings.UiPort = previousUiPort;
            Environment.SetEnvironmentVariable("ETV_CONFIG_FOLDER", null);
            if (Directory.Exists(tempConfig))
            {
                try { Directory.Delete(tempConfig, true); } catch { }
            }
        }
    }
}
