using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Scheduling.YamlScheduling;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class SequentialPlayoutDeliveryPlaybackTests
{
    private IFileSystem _fileSystem;
    private IConfigElementRepository _config;
    private IMediaCollectionRepository _mediaCollectionRepo;
    private ISequentialScheduleValidator _validator;
    private SequentialPlayoutBuilder _builder;

    [SetUp]
    public void SetUp()
    {
        _fileSystem = Substitute.For<IFileSystem>();
        _config = Substitute.For<IConfigElementRepository>();
        _mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        _validator = Substitute.For<ISequentialScheduleValidator>();

        _builder = new SequentialPlayoutBuilder(
            _fileSystem,
            _config,
            _mediaCollectionRepo,
            _validator,
            NullLogger<SequentialPlayoutBuilder>.Instance);
    }

    [Test]
    public async Task Build_Playlist_Sequential_Across_3_Consecutive_Runs_Should_Continue_From_Previous_Index()
    {
        var movies = Enumerable.Range(1, 5).Select(i => new Movie
        {
            Id = 1000 + i,
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1) }]
        }).Cast<MediaItem>().ToList();

        var playlistItem = new PlaylistItem
        {
            Id = 1,
            PlaylistId = 200,
            Index = 0,
            PlayAll = true,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemMap = new Dictionary<PlaylistItem, List<MediaItem>>
        {
            { playlistItem, movies }
        };

        _mediaCollectionRepo.GetPlaylistItemMap(200, Arg.Any<CancellationToken>())
            .Returns(itemMap);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Number = "1", Name = "Canal Playlist" };
        var playout = new Playout
        {
            Id = 20,
            ChannelId = 1,
            Channel = channel,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = 200,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var emptyRef = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero);

        // Execução 1
        var res1 = await _builder.Build(start, playout, emptyRef, PlayoutBuildMode.Reset, CancellationToken.None);
        res1.IsRight.ShouldBeTrue();
        var items1 = res1.RightToSeq().Head().AddedItems;
        items1.Count.ShouldBeGreaterThan(0);
        items1[0].MediaItemId.ShouldBe(1001);
        var lastItem1 = items1.Last();

        // Execução 2
        var nextStart2 = new DateTimeOffset(lastItem1.Finish, TimeSpan.Zero);
        var ref2 = new PlayoutReferenceData(channel, [lastItem1], null, [], [], TimeSpan.Zero);
        var res2 = await _builder.Build(nextStart2, playout, ref2, PlayoutBuildMode.Continue, CancellationToken.None);
        res2.IsRight.ShouldBeTrue();
        var items2 = res2.RightToSeq().Head().AddedItems;
        items2.Count.ShouldBeGreaterThan(0);
        int expectedIndex2 = (movies.FindIndex(m => m.Id == lastItem1.MediaItemId) + 1) % movies.Count;
        items2[0].MediaItemId.ShouldBe(movies[expectedIndex2].Id);
        var lastItem2 = items2.Last();

        // Execução 3
        var nextStart3 = new DateTimeOffset(lastItem2.Finish, TimeSpan.Zero);
        var ref3 = new PlayoutReferenceData(channel, [lastItem2], null, [], [], TimeSpan.Zero);
        var res3 = await _builder.Build(nextStart3, playout, ref3, PlayoutBuildMode.Continue, CancellationToken.None);
        res3.IsRight.ShouldBeTrue();
        var items3 = res3.RightToSeq().Head().AddedItems;
        items3.Count.ShouldBeGreaterThan(0);
        int expectedIndex3 = (movies.FindIndex(m => m.Id == lastItem2.MediaItemId) + 1) % movies.Count;
        items3[0].MediaItemId.ShouldBe(movies[expectedIndex3].Id);
    }

    [Test]
    public async Task Build_Playlist_Aleatorio_Should_Shuffle_Queue()
    {
        var movies = Enumerable.Range(1, 10).Select(i => new Movie
        {
            Id = 2000 + i,
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromHours(1) }]
        }).Cast<MediaItem>().ToList();

        var playlistItem = new PlaylistItem
        {
            Id = 2,
            PlaylistId = 300,
            Index = 0,
            PlayAll = true,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemMap = new Dictionary<PlaylistItem, List<MediaItem>>
        {
            { playlistItem, movies }
        };

        _mediaCollectionRepo.GetPlaylistItemMap(300, Arg.Any<CancellationToken>())
            .Returns(itemMap);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Number = "1", Name = "Canal Playlist" };
        var playout = new Playout
        {
            Id = 30,
            ChannelId = 1,
            Channel = channel,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = 300,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Aleatorio,
            Seed = 42,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero);

        var res = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);
        res.IsRight.ShouldBeTrue();
        var items = res.RightToSeq().Head().AddedItems;

        items.Count.ShouldBeGreaterThanOrEqualTo(10);
        var first10Ids = items.Take(10).Map(i => i.MediaItemId).ToList();
        var originalIds = movies.Map(m => m.Id).ToList();

        first10Ids.ShouldNotBe(originalIds);
        first10Ids.OrderBy(id => id).ToList().ShouldBe(originalIds);
    }

    [Test]
    public async Task Build_Playlist_PlayOnce_With_3_Items_Should_Complete_And_Set_CompletedAt()
    {
        var movies = new List<MediaItem>
        {
            new Movie { Id = 3001, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] },
            new Movie { Id = 3002, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] },
            new Movie { Id = 3003, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] }
        };

        var playlistItem = new PlaylistItem
        {
            Id = 3,
            PlaylistId = 400,
            Index = 0,
            PlayAll = true,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemMap = new Dictionary<PlaylistItem, List<MediaItem>>
        {
            { playlistItem, movies }
        };

        _mediaCollectionRepo.GetPlaylistItemMap(400, Arg.Any<CancellationToken>())
            .Returns(itemMap);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Number = "1", Name = "Canal Playlist" };
        var playout = new Playout
        {
            Id = 40,
            ChannelId = 1,
            Channel = channel,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = 400,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 5,
            CompletedAt = null
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero);

        var res = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);
        res.IsRight.ShouldBeTrue();
        var buildResult = res.RightToSeq().Head();

        buildResult.AddedItems.Count.ShouldBe(3);
        buildResult.AddedItems[0].MediaItemId.ShouldBe(3001);
        buildResult.AddedItems[1].MediaItemId.ShouldBe(3002);
        buildResult.AddedItems[2].MediaItemId.ShouldBe(3003);

        playout.CompletedAt.ShouldNotBeNull();
        playout.CompletedAt.Value.ShouldBe(start.AddHours(3));
    }
}
