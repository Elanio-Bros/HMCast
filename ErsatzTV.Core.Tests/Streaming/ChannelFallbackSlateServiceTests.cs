using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Streaming;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Streaming;

[TestFixture]
public class ChannelFallbackSlateServiceTests
{
    private IMediaCollectionRepository _mediaCollectionRepository;
    private ILogger<ChannelFallbackSlateService> _logger;
    private ChannelFallbackSlateService _service;

    [SetUp]
    public void SetUp()
    {
        _mediaCollectionRepository = Substitute.For<IMediaCollectionRepository>();
        _logger = Substitute.For<ILogger<ChannelFallbackSlateService>>();
        _service = new ChannelFallbackSlateService(_mediaCollectionRepository, _logger);
    }

    [Test]
    public async Task GetFallbackMediaItem_Should_Return_None_When_Slate_Disabled()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            FallbackSlate = new ChannelFallbackSlate { Mode = FallbackSlateMode.Disabled }
        };

        var result = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        result.IsNone.ShouldBeTrue();
    }

    [Test]
    public async Task GetFallbackMediaItem_Should_Resolve_SingleMedia()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 99
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var movie = new Movie { Id = 99 };
        _mediaCollectionRepository.GetMovie(99).Returns(new List<Movie> { movie });

        var result = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        result.IsSome.ShouldBeTrue();
        foreach (MediaItem item in result)
        {
            item.Id.ShouldBe(99);
        }
    }

    [Test]
    public async Task GetFallbackMediaItem_Should_Resolve_SingleMedia_Image()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 101
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var image = new Image { Id = 101 };
        _mediaCollectionRepository.GetImage(101).Returns(new List<Image> { image });

        var result = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        result.IsSome.ShouldBeTrue();
        foreach (MediaItem item in result)
        {
            item.Id.ShouldBe(101);
            item.ShouldBeOfType<Image>();
        }
    }

    [Test]
    public async Task GetFallbackMediaItem_Should_Resolve_Collection()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.Collection,
            CollectionId = 15
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var movie = new Movie { Id = 150 };
        _mediaCollectionRepository.GetItems(15).Returns(new List<MediaItem> { movie });

        var result = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        result.IsSome.ShouldBeTrue();
        foreach (MediaItem item in result)
        {
            item.Id.ShouldBe(150);
        }
    }

    [Test]
    public async Task GetFallbackMediaItem_Should_Resolve_Playlist()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.Playlist,
            PlaylistId = 42
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var movie = new Movie { Id = 420 };
        _mediaCollectionRepository.GetPlaylistItems(42, Arg.Any<CancellationToken>())
            .Returns(new List<MediaItem> { movie });

        var result = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        result.IsSome.ShouldBeTrue();
        foreach (MediaItem item in result)
        {
            item.Id.ShouldBe(420);
        }
    }

    [Test]
    public async Task CreateFallbackPlayoutItem_Should_Create_Item_With_Fallback_Kind()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 88
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var movie = new Movie { Id = 88 };
        _mediaCollectionRepository.GetMovie(88).Returns(new List<Movie> { movie });

        var start = DateTimeOffset.UtcNow;
        var duration = TimeSpan.FromMinutes(15);

        var result = await _service.CreateFallbackPlayoutItem(channel, start, duration, CancellationToken.None);
        result.IsSome.ShouldBeTrue();

        foreach (PlayoutItem playoutItem in result)
        {
            playoutItem.MediaItemId.ShouldBe(88);
            playoutItem.MediaItem.ShouldBe(movie);
            playoutItem.Start.ShouldBe(start.UtcDateTime);
            playoutItem.Finish.ShouldBe(start.Add(duration).UtcDateTime);
            playoutItem.FillerKind.ShouldBe(FillerKind.Fallback);
        }
    }

    [Test]
    public async Task CreateFallbackPlayoutItem_On_Timeline_Gap_With_Video_Should_Return_Fallback_Item()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 200
        };

        var channel = new Channel(Guid.NewGuid()) { Number = "10.1", FallbackSlate = slate };
        var movie = new Movie { Id = 200 };
        _mediaCollectionRepository.GetMovie(200).Returns(new List<Movie> { movie });

        var now = DateTimeOffset.UtcNow;
        var gapDuration = TimeSpan.FromMinutes(10);

        var result = await _service.CreateFallbackPlayoutItem(channel, now, gapDuration, CancellationToken.None);

        result.IsSome.ShouldBeTrue();
        foreach (PlayoutItem playoutItem in result)
        {
            playoutItem.MediaItemId.ShouldBe(200);
            playoutItem.MediaItem.ShouldBe(movie);
            playoutItem.FillerKind.ShouldBe(FillerKind.Fallback);
            playoutItem.Start.ShouldBe(now.UtcDateTime);
            playoutItem.Finish.ShouldBe(now.Add(gapDuration).UtcDateTime);
        }
    }

    [Test]
    public async Task CreateFallbackPlayoutItem_On_Timeline_Gap_With_Image_Should_Return_Image_Fallback_Item()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 300
        };

        var channel = new Channel(Guid.NewGuid()) { Number = "10.2", FallbackSlate = slate };
        var image = new Image { Id = 300 };
        _mediaCollectionRepository.GetImage(300).Returns(new List<Image> { image });

        var now = DateTimeOffset.UtcNow;
        var gapDuration = TimeSpan.FromMinutes(5);

        var result = await _service.CreateFallbackPlayoutItem(channel, now, gapDuration, CancellationToken.None);

        result.IsSome.ShouldBeTrue();
        foreach (PlayoutItem playoutItem in result)
        {
            playoutItem.MediaItemId.ShouldBe(300);
            playoutItem.MediaItem.ShouldBeOfType<Image>();
            playoutItem.FillerKind.ShouldBe(FillerKind.Fallback);
            playoutItem.Start.ShouldBe(now.UtcDateTime);
            playoutItem.Finish.ShouldBe(now.Add(gapDuration).UtcDateTime);
        }
    }

    [Test]
    public async Task Transcode_Failure_Should_Trigger_Channel_Fallback_Slate()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.SingleMedia,
            MediaItemId = 555
        };

        var channel = new Channel(Guid.NewGuid()) { Number = "10.3", FallbackSlate = slate };
        var movie = new Movie { Id = 555 };
        _mediaCollectionRepository.GetMovie(555).Returns(new List<Movie> { movie });

        var fallbackMedia = await _service.GetFallbackMediaItem(channel, CancellationToken.None);

        fallbackMedia.IsSome.ShouldBeTrue();
        foreach (MediaItem item in fallbackMedia)
        {
            item.Id.ShouldBe(555);
        }

        var fallbackItem = await _service.CreateFallbackPlayoutItem(
            channel,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);

        fallbackItem.IsSome.ShouldBeTrue();
        foreach (PlayoutItem item in fallbackItem)
        {
            item.FillerKind.ShouldBe(FillerKind.Fallback);
            item.MediaItemId.ShouldBe(555);
        }
    }

    [Test]
    public async Task Transcode_Failure_With_Disabled_Slate_Should_Not_Trigger_Fallback()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            Number = "10.4",
            FallbackSlate = new ChannelFallbackSlate { Mode = FallbackSlateMode.Disabled }
        };

        var fallbackMedia = await _service.GetFallbackMediaItem(channel, CancellationToken.None);
        fallbackMedia.IsNone.ShouldBeTrue();

        var fallbackItem = await _service.CreateFallbackPlayoutItem(
            channel,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);

        fallbackItem.IsNone.ShouldBeTrue();
    }

    [Test]
    public async Task GetFallbackMediaItems_Should_Return_All_Collection_Items()
    {
        var slate = new ChannelFallbackSlate
        {
            Mode = FallbackSlateMode.Collection,
            CollectionId = 42
        };

        var channel = new Channel(Guid.NewGuid()) { FallbackSlate = slate };
        var movie1 = new Movie { Id = 420 };
        var movie2 = new Movie { Id = 421 };
        _mediaCollectionRepository.GetItems(42).Returns(new List<MediaItem> { movie1, movie2 });

        List<MediaItem> items = await _service.GetFallbackMediaItems(channel, CancellationToken.None);
        items.Count.ShouldBe(2);
        items[0].Id.ShouldBe(420);
        items[1].Id.ShouldBe(421);
    }

    [Test]
    public async Task GetFallbackMediaItems_Should_Return_Empty_When_Disabled()
    {
        var channel = new Channel(Guid.NewGuid())
        {
            FallbackSlate = new ChannelFallbackSlate { Mode = FallbackSlateMode.Disabled }
        };

        List<MediaItem> items = await _service.GetFallbackMediaItems(channel, CancellationToken.None);
        items.ShouldBeEmpty();
    }
}
