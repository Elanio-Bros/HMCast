using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class UniversalPlayoutRouterTests
{
    private IPlayoutBuilder _playoutBuilder;
    private ISequentialPlayoutBuilder _sequentialPlayoutBuilder;
    private IDirectSourcePlayoutBuilder _directSourcePlayoutBuilder;
    private IMediaCollectionRepository _mediaCollectionRepository;
    private ILogger<UniversalPlayoutRouter> _routerLogger;
    private ILogger<DirectSourcePlayoutBuilder> _directBuilderLogger;
    private UniversalPlayoutRouter _router;

    [SetUp]
    public void SetUp()
    {
        _playoutBuilder = Substitute.For<IPlayoutBuilder>();
        _sequentialPlayoutBuilder = Substitute.For<ISequentialPlayoutBuilder>();
        _directSourcePlayoutBuilder = Substitute.For<IDirectSourcePlayoutBuilder>();
        _mediaCollectionRepository = Substitute.For<IMediaCollectionRepository>();
        _routerLogger = Substitute.For<ILogger<UniversalPlayoutRouter>>();
        _directBuilderLogger = Substitute.For<ILogger<DirectSourcePlayoutBuilder>>();

        _router = new UniversalPlayoutRouter(
            _playoutBuilder,
            _sequentialPlayoutBuilder,
            _directSourcePlayoutBuilder,
            _routerLogger);
    }

    [Test]
    public async Task RouteAndBuild_Should_Route_To_PlayoutBuilder_For_Schedule()
    {
        var playout = new Playout
        {
            Id = 1,
            SourceKind = ProgramScheduleSourceKind.Schedule
        };

        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);
        var expectedResult = PlayoutBuildResult.Empty;

        _playoutBuilder.Build(
            Arg.Any<DateTimeOffset>(),
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            Arg.Any<CancellationToken>())
            .Returns(expectedResult);

        var start = DateTimeOffset.UtcNow;
        var result = await _router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        await _playoutBuilder.Received(1).Build(start, playout, referenceData, PlayoutBuildMode.Continue, Arg.Any<CancellationToken>());
        await _sequentialPlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
        await _directSourcePlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
    }

    [Test]
    public async Task RouteAndBuild_Should_Route_To_SequentialPlayoutBuilder_For_Playlist()
    {
        var playout = new Playout
        {
            Id = 2,
            SourceKind = ProgramScheduleSourceKind.Playlist
        };

        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);
        var expectedResult = PlayoutBuildResult.Empty;

        _sequentialPlayoutBuilder.Build(
            Arg.Any<DateTimeOffset>(),
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            Arg.Any<CancellationToken>())
            .Returns(expectedResult);

        var start = DateTimeOffset.UtcNow;
        var result = await _router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        await _sequentialPlayoutBuilder.Received(1).Build(start, playout, referenceData, PlayoutBuildMode.Continue, Arg.Any<CancellationToken>());
        await _playoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
        await _directSourcePlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
    }

    [TestCase(ProgramScheduleSourceKind.Library)]
    [TestCase(ProgramScheduleSourceKind.Collection)]
    [TestCase(ProgramScheduleSourceKind.MediaItem)]
    [TestCase(ProgramScheduleSourceKind.Folder)]
    public async Task RouteAndBuild_Should_Route_To_DirectSourcePlayoutBuilder_For_Direct_Sources(ProgramScheduleSourceKind sourceKind)
    {
        var playout = new Playout
        {
            Id = 3,
            SourceKind = sourceKind,
            SourceId = 100
        };

        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);
        var expectedResult = PlayoutBuildResult.Empty;

        _directSourcePlayoutBuilder.Build(
            Arg.Any<DateTimeOffset>(),
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            Arg.Any<CancellationToken>())
            .Returns(expectedResult);

        var start = DateTimeOffset.UtcNow;
        var result = await _router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        await _directSourcePlayoutBuilder.Received(1).Build(start, playout, referenceData, PlayoutBuildMode.Continue, Arg.Any<CancellationToken>());
        await _playoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
        await _sequentialPlayoutBuilder.DidNotReceiveWithAnyArgs().Build(default, default, default, default, default);
    }

    [Test]
    public async Task RouteAndBuild_Library_With_Loop_Should_Generate_Items_Without_Schedule()
    {
        var directBuilder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _directBuilderLogger);
        var router = new UniversalPlayoutRouter(_playoutBuilder, _sequentialPlayoutBuilder, directBuilder, _routerLogger);

        var movie1 = new Movie
        {
            Id = 501,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 502,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2) } }
        };

        _mediaCollectionRepository.GetItemsFromLibrary(77).Returns(new List<MediaItem> { movie1, movie2 });

        var playout = new Playout
        {
            Id = 10,
            SourceId = 77,
            SourceKind = ProgramScheduleSourceKind.Library,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1,
            ProgramSchedule = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        // Sem ProgramSchedule
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            var totalDuration = buildResult.AddedItems.Last().Finish - start.UtcDateTime;
            totalDuration.TotalHours.ShouldBeGreaterThanOrEqualTo(24);

            // Verifica que gerou em loop intercalando 501 e 502
            buildResult.AddedItems[0].MediaItemId.ShouldBe(501);
            buildResult.AddedItems[1].MediaItemId.ShouldBe(502);
            buildResult.AddedItems[2].MediaItemId.ShouldBe(501);
        }
    }

    [Test]
    public async Task RouteAndBuild_Collection_With_Shuffle_Should_Generate_Shuffled_Items()
    {
        var directBuilder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _directBuilderLogger);
        var router = new UniversalPlayoutRouter(_playoutBuilder, _sequentialPlayoutBuilder, directBuilder, _routerLogger);

        var movies = Enumerable.Range(1, 10).Select(i => new Movie
        {
            Id = 1000 + i,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        }).Cast<MediaItem>().ToList();

        _mediaCollectionRepository.GetItems(88).Returns(movies);

        var playout = new Playout
        {
            Id = 11,
            SourceId = 88,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Aleatorio,
            Seed = 42,
            DaysToBuild = 1,
            ProgramSchedule = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThanOrEqualTo(10);
            var first10Ids = buildResult.AddedItems.Take(10).Map(i => i.MediaItemId).ToList();
            var originalIds = movies.Map(m => m.Id).ToList();

            // A ordem do shuffle deve ser diferente da ordem sequencial original
            first10Ids.ShouldNotBe(originalIds);
            // Porém deve conter exatamente os mesmos IDs
            first10Ids.OrderBy(id => id).ToList().ShouldBe(originalIds);
        }
    }

    [Test]
    public async Task RouteAndBuild_DirectSource_With_PlayOnce_Should_Terminate_Without_Repeating()
    {
        var directBuilder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _directBuilderLogger);
        var router = new UniversalPlayoutRouter(_playoutBuilder, _sequentialPlayoutBuilder, directBuilder, _routerLogger);

        var movie1 = new Movie
        {
            Id = 701,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 702,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie3 = new Movie
        {
            Id = 703,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };

        _mediaCollectionRepository.GetItems(99).Returns(new List<MediaItem> { movie1, movie2, movie3 });

        var playout = new Playout
        {
            Id = 12,
            SourceId = 99,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DaysToBuild = 5, // 5 dias, mas PlayOnce deve parar após 3 horas
            ProgramSchedule = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBe(3);
            buildResult.AddedItems.Map(i => i.MediaItemId).ToList().ShouldBe(new List<int> { 701, 702, 703 });
        }
    }

    [Test]
    public async Task RouteAndBuild_DirectSource_With_Sequencial_Should_Resume_From_Last_Item()
    {
        var directBuilder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _directBuilderLogger);
        var router = new UniversalPlayoutRouter(_playoutBuilder, _sequentialPlayoutBuilder, directBuilder, _routerLogger);

        var movie1 = new Movie
        {
            Id = 801,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 802,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie3 = new Movie
        {
            Id = 803,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };

        _mediaCollectionRepository.GetItems(111).Returns(new List<MediaItem> { movie1, movie2, movie3 });

        var playout = new Playout
        {
            Id = 13,
            SourceId = 111,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 1,
            ProgramSchedule = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var lastItem = new PlayoutItem
        {
            MediaItemId = 802,
            Start = start.AddHours(-1).UtcDateTime,
            Finish = start.UtcDateTime
        };
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [lastItem], null, [], [], TimeSpan.Zero);

        var result = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            // O próximo sequencial após 802 é o 803
            buildResult.AddedItems[0].MediaItemId.ShouldBe(803);
        }
    }

    [Test]
    public async Task RouteAndBuild_Folder_With_Loop_Should_Generate_Items_Using_GetItemsFromFolder()
    {
        var directBuilder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _directBuilderLogger);
        var router = new UniversalPlayoutRouter(_playoutBuilder, _sequentialPlayoutBuilder, directBuilder, _routerLogger);

        var movie1 = new Movie
        {
            Id = 901,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 902,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2) } }
        };

        _mediaCollectionRepository.GetItemsFromFolder(88, "A/sub").Returns(new List<MediaItem> { movie1, movie2 });

        var playout = new Playout
        {
            Id = 14,
            SourceKind = ProgramScheduleSourceKind.Folder,
            FolderLibraryId = 88,
            Folder = "A/sub",
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1,
            ProgramSchedule = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await router.RouteAndBuild(start, playout, referenceData, PlayoutBuildMode.Continue, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        await _mediaCollectionRepository.Received(1).GetItemsFromFolder(88, "A/sub");
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            buildResult.AddedItems[0].MediaItemId.ShouldBe(901);
            buildResult.AddedItems[1].MediaItemId.ShouldBe(902);
        }
    }
}
