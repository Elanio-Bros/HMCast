using System;
using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class CommercialPlayoutBuilderTests
{
    private ProgramScheduleItemScheduler _scheduler;
    private Random _random;
    private CancellationToken _cancellationToken;

    [SetUp]
    public void SetUp()
    {
        _scheduler = new ProgramScheduleItemScheduler(NullLogger.Instance);
        _random = new Random(42);
        _cancellationToken = CancellationToken.None;
    }

    [Test]
    public void CommercialPreset_With_Single_Media_Item_Should_Inject_Single_Media()
    {
        var singleCommercialMedia = new OtherVideo
        {
            Id = 991,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Single Promo Bumper" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(2) }]
        };

        var preset = new CommercialPreset
        {
            Id = 1,
            Name = "Single Media Preset",
            Kind = CommercialKind.Preroll,
            MediaItem = singleCommercialMedia
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = preset,
                    Placement = CommercialBreakPlacement.BeforeItem
                }
            ]
        };

        var movie = TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1));
        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Preroll commercial + movie
        result.PlayoutItems.Count.ShouldBe(2);
        result.PlayoutItems[0].MediaItemId.ShouldBe(991);
        result.PlayoutItems[0].FillerKind.ShouldBe(FillerKind.PreRoll);
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(2).UtcDateTime);

        result.PlayoutItems[1].MediaItemId.ShouldBe(1);
        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.None);
        result.PlayoutItems[1].Start.ShouldBe(startTime.AddMinutes(2).UtcDateTime);
        result.PlayoutItems[1].Finish.ShouldBe(startTime.AddMinutes(32).UtcDateTime);
    }

    [Test]
    public void CommercialPreset_With_Collection_Should_Inject_Collection_In_PlaybackOrder()
    {
        var comm1 = new OtherVideo
        {
            Id = 901,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Commercial 1", ReleaseDate = new DateTime(2026, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromSeconds(30) }]
        };
        var comm2 = new OtherVideo
        {
            Id = 902,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Commercial 2", ReleaseDate = new DateTime(2026, 1, 2) }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromSeconds(30) }]
        };

        var collection = new Collection
        {
            Id = 10,
            Name = "Commercial Block",
            MediaItems = [comm1, comm2]
        };

        var preset = new CommercialPreset
        {
            Id = 2,
            Name = "Collection Preset",
            Kind = CommercialKind.Preroll,
            Collection = collection,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = preset,
                    Placement = CommercialBreakPlacement.BeforeItem
                }
            ]
        };

        var movie = TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1));
        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // 2 commercial items in chronological order + 1 movie
        result.PlayoutItems.Count.ShouldBe(3);
        result.PlayoutItems[0].MediaItemId.ShouldBe(901);
        result.PlayoutItems[0].FillerKind.ShouldBe(FillerKind.PreRoll);
        result.PlayoutItems[1].MediaItemId.ShouldBe(902);
        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.PreRoll);
        result.PlayoutItems[2].MediaItemId.ShouldBe(1);
        result.PlayoutItems[2].FillerKind.ShouldBe(FillerKind.None);
    }

    [Test]
    public void Midroll_With_2_Chapters_Should_Generate_2_Insertions()
    {
        var midrollMedia = new OtherVideo
        {
            Id = 888,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Midroll Bumper" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(2) }]
        };

        var preset = new CommercialPreset
        {
            Id = 3,
            Name = "Midroll Preset",
            Kind = CommercialKind.Midroll,
            MediaItem = midrollMedia
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = preset,
                    Placement = CommercialBreakPlacement.MidrollChapters
                }
            ]
        };

        // Movie with 2 chapters: 0-15m and 15-30m
        var movie = new Movie
        {
            Id = 10,
            MovieMetadata = [new MovieMetadata { Title = "Movie With Chapters" }],
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(30),
                    Chapters =
                    [
                        new MediaChapter { StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromMinutes(15), Title = "Chapter 1" },
                        new MediaChapter { StartTime = TimeSpan.FromMinutes(15), EndTime = TimeSpan.FromMinutes(30), Title = "Chapter 2" }
                    ]
                }
            ]
        };

        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Sequence: Chapter 1 (15m) -> Midroll 1 (2m) -> Chapter 2 (15m) -> Midroll 2 (2m)
        result.PlayoutItems.Count.ShouldBe(4);

        // Exactly 2 midroll insertions generated
        result.PlayoutItems.Count(p => p.FillerKind == FillerKind.MidRoll).ShouldBe(2);

        // Check Chapter 1
        result.PlayoutItems[0].MediaItemId.ShouldBe(10);
        result.PlayoutItems[0].FillerKind.ShouldBe(FillerKind.None);
        result.PlayoutItems[0].InPoint.ShouldBe(TimeSpan.Zero);
        result.PlayoutItems[0].OutPoint.ShouldBe(TimeSpan.FromMinutes(15));
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(15).UtcDateTime);

        // Check Midroll 1
        result.PlayoutItems[1].MediaItemId.ShouldBe(888);
        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.MidRoll);
        result.PlayoutItems[1].Start.ShouldBe(startTime.AddMinutes(15).UtcDateTime);
        result.PlayoutItems[1].Finish.ShouldBe(startTime.AddMinutes(17).UtcDateTime);

        // Check Chapter 2
        result.PlayoutItems[2].MediaItemId.ShouldBe(10);
        result.PlayoutItems[2].FillerKind.ShouldBe(FillerKind.None);
        result.PlayoutItems[2].InPoint.ShouldBe(TimeSpan.FromMinutes(15));
        result.PlayoutItems[2].OutPoint.ShouldBe(TimeSpan.FromMinutes(30));
        result.PlayoutItems[2].Start.ShouldBe(startTime.AddMinutes(17).UtcDateTime);
        result.PlayoutItems[2].Finish.ShouldBe(startTime.AddMinutes(32).UtcDateTime);

        // Check Midroll 2
        result.PlayoutItems[3].MediaItemId.ShouldBe(888);
        result.PlayoutItems[3].FillerKind.ShouldBe(FillerKind.MidRoll);
        result.PlayoutItems[3].Start.ShouldBe(startTime.AddMinutes(32).UtcDateTime);
        result.PlayoutItems[3].Finish.ShouldBe(startTime.AddMinutes(34).UtcDateTime);
    }

    [Test]
    public void Midroll_With_2_MediaSkips_Should_Generate_2_Insertions()
    {
        var midrollMedia = new OtherVideo
        {
            Id = 889,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Midroll Bumper" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(1) }]
        };

        var preset = new CommercialPreset
        {
            Id = 4,
            Name = "Midroll MediaSkip Preset",
            Kind = CommercialKind.Midroll,
            MediaItem = midrollMedia
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = preset,
                    Placement = CommercialBreakPlacement.MidrollChapters
                }
            ]
        };

        // Movie with 2 MediaSkips: at 10m and 20m in a 30m movie
        var movie = new Movie
        {
            Id = 20,
            MovieMetadata = [new MovieMetadata { Title = "Movie With Skips" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(30) }],
            MediaSkips =
            [
                new MediaSkip { Start = TimeSpan.FromMinutes(10), End = TimeSpan.FromMinutes(10), Kind = MediaSkipKind.Cut },
                new MediaSkip { Start = TimeSpan.FromMinutes(20), End = TimeSpan.FromMinutes(20), Kind = MediaSkipKind.Cut }
            ]
        };

        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Sequence: Part 1 (10m) -> Midroll 1 (1m) -> Part 2 (10m) -> Midroll 2 (1m) -> Part 3 (10m)
        result.PlayoutItems.Count.ShouldBe(5);

        // Exactly 2 midroll insertions generated
        result.PlayoutItems.Count(p => p.FillerKind == FillerKind.MidRoll).ShouldBe(2);

        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.MidRoll);
        result.PlayoutItems[3].FillerKind.ShouldBe(FillerKind.MidRoll);
    }

    [Test]
    public void Preroll_And_Postroll_Should_Be_In_Correct_Order()
    {
        var prerollMedia = new OtherVideo
        {
            Id = 701,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Intro Bumper" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(1) }]
        };

        var postrollMedia = new OtherVideo
        {
            Id = 702,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "Outro Bumper" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(2) }]
        };

        var prerollPreset = new CommercialPreset
        {
            Id = 5,
            Name = "Preroll Preset",
            Kind = CommercialKind.Preroll,
            MediaItem = prerollMedia
        };

        var postrollPreset = new CommercialPreset
        {
            Id = 6,
            Name = "Postroll Preset",
            Kind = CommercialKind.Postroll,
            MediaItem = postrollMedia
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = prerollPreset,
                    Placement = CommercialBreakPlacement.BeforeItem
                },
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = postrollPreset,
                    Placement = CommercialBreakPlacement.AfterItem
                }
            ]
        };

        var movie = TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1));
        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Sequence: Preroll (1m) -> Content (30m) -> Postroll (2m)
        result.PlayoutItems.Count.ShouldBe(3);

        result.PlayoutItems[0].FillerKind.ShouldBe(FillerKind.PreRoll);
        result.PlayoutItems[0].MediaItemId.ShouldBe(701);
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(1).UtcDateTime);

        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.None);
        result.PlayoutItems[1].MediaItemId.ShouldBe(1);
        result.PlayoutItems[1].Start.ShouldBe(startTime.AddMinutes(1).UtcDateTime);
        result.PlayoutItems[1].Finish.ShouldBe(startTime.AddMinutes(31).UtcDateTime);

        result.PlayoutItems[2].FillerKind.ShouldBe(FillerKind.PostRoll);
        result.PlayoutItems[2].MediaItemId.ShouldBe(702);
        result.PlayoutItems[2].Start.ShouldBe(startTime.AddMinutes(31).UtcDateTime);
        result.PlayoutItems[2].Finish.ShouldBe(startTime.AddMinutes(33).UtcDateTime);

        // Strict order verification: Preroll start < Content start < Postroll start
        result.PlayoutItems[0].Start.ShouldBeLessThan(result.PlayoutItems[1].Start);
        result.PlayoutItems[1].Start.ShouldBeLessThan(result.PlayoutItems[2].Start);
    }

    [Test]
    public void Schedule_FixedTimeBlock_60min_With_45min_Content_Filled_By_Filler()
    {
        var fillerMedia = new OtherVideo
        {
            Id = 555,
            OtherVideoMetadata = [new OtherVideoMetadata { Title = "15min Filler Short" }],
            MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(15) }]
        };

        var commercialPreset = new CommercialPreset
        {
            Id = 7,
            Name = "Block Filler",
            Kind = CommercialKind.Filler,
            MediaItem = fillerMedia
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            DurationMode = ScheduleItemDurationMode.FixedTimeBlock,
            TargetDuration = TimeSpan.FromMinutes(60),
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = commercialPreset,
                    Placement = CommercialBreakPlacement.GapFiller
                }
            ]
        };

        // 45 min movie leaving 15 min folga
        var movie = TestMovie(1, TimeSpan.FromMinutes(45), new DateTime(2026, 1, 1));
        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Sequence: Content (45m) -> Filler (15m)
        result.PlayoutItems.Count.ShouldBe(2);

        result.PlayoutItems[0].MediaItemId.ShouldBe(1);
        result.PlayoutItems[0].FillerKind.ShouldBe(FillerKind.None);
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(45).UtcDateTime);

        result.PlayoutItems[1].MediaItemId.ShouldBe(555);
        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.Tail);
        result.PlayoutItems[1].Start.ShouldBe(startTime.AddMinutes(45).UtcDateTime);
        result.PlayoutItems[1].Finish.ShouldBe(startTime.AddMinutes(60).UtcDateTime);

        // Total block is fully filled to 60 min, folga becomes Zero
        result.Folga.ShouldBe(TimeSpan.Zero);
        result.RemainingDuration.ShouldBe(TimeSpan.Zero);
        result.State.CurrentTime.ShouldBe(startTime.AddMinutes(60));
        (result.PlayoutItems.Last().Finish - result.PlayoutItems.First().Start).ShouldBe(TimeSpan.FromMinutes(60));
    }

    [Test]
    public void CommercialPreset_With_Pad_Should_Inject_Padding()
    {
        var padPreset = new CommercialPreset
        {
            Id = 8,
            Name = "Pad Preset 20s",
            Kind = CommercialKind.Pad,
            PadSeconds = 20
        };

        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            Commercials =
            [
                new ProgramScheduleItemCommercial
                {
                    CommercialPreset = padPreset,
                    Placement = CommercialBreakPlacement.AfterItem
                }
            ]
        };

        var movie = TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1));
        var enumerators = CreateEnumerators(scheduleItem, [movie]);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        result.PlayoutItems.Count.ShouldBe(2);
        result.PlayoutItems[0].MediaItemId.ShouldBe(1);
        result.PlayoutItems[1].FillerKind.ShouldBe(FillerKind.PostRoll);
        (result.PlayoutItems[1].Finish - result.PlayoutItems[1].Start).ShouldBe(TimeSpan.FromSeconds(20));
    }

    [Test]
    public void PlaylistQueueItems_With_Preroll_Midroll_Postroll_Should_Build_Correct_Queue()
    {
        var preroll = new OtherVideo { Id = 101, MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(1) }] };
        var midroll = new OtherVideo { Id = 102, MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(2) }] };
        var postroll = new OtherVideo { Id = 103, MediaVersions = [new MediaVersion { Duration = TimeSpan.FromMinutes(3) }] };

        var playlistItem = new PlaylistItem
        {
            Id = 1,
            Commercials =
            [
                new PlaylistItemCommercial
                {
                    CommercialPreset = new CommercialPreset { Kind = CommercialKind.Preroll, MediaItem = preroll },
                    Placement = CommercialBreakPlacement.BeforeItem
                },
                new PlaylistItemCommercial
                {
                    CommercialPreset = new CommercialPreset { Kind = CommercialKind.Midroll, MediaItem = midroll },
                    Placement = CommercialBreakPlacement.MidrollChapters
                },
                new PlaylistItemCommercial
                {
                    CommercialPreset = new CommercialPreset { Kind = CommercialKind.Postroll, MediaItem = postroll },
                    Placement = CommercialBreakPlacement.AfterItem
                }
            ]
        };

        var movie = new Movie
        {
            Id = 50,
            MediaVersions =
            [
                new MediaVersion
                {
                    Duration = TimeSpan.FromMinutes(30),
                    Chapters =
                    [
                        new MediaChapter { StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromMinutes(15) },
                        new MediaChapter { StartTime = TimeSpan.FromMinutes(15), EndTime = TimeSpan.FromMinutes(30) }
                    ]
                }
            ]
        };

        List<CommercialQueueItem> queue = CommercialPlayoutBuilder.BuildPlaylistQueueItems(
            playlistItem,
            [movie]);

        // Queue: Preroll (101) -> Chapter 1 (50) -> Midroll 1 (102) -> Chapter 2 (50) -> Midroll 2 (102) -> Postroll (103)
        queue.Count.ShouldBe(6);
        queue[0].MediaItem.Id.ShouldBe(101);
        queue[0].FillerKind.ShouldBe(FillerKind.PreRoll);

        queue[1].MediaItem.Id.ShouldBe(50);
        queue[1].FillerKind.ShouldBe(FillerKind.None);

        queue[2].MediaItem.Id.ShouldBe(102);
        queue[2].FillerKind.ShouldBe(FillerKind.MidRoll);

        queue[3].MediaItem.Id.ShouldBe(50);
        queue[3].FillerKind.ShouldBe(FillerKind.None);

        queue[4].MediaItem.Id.ShouldBe(102);
        queue[4].FillerKind.ShouldBe(FillerKind.MidRoll);

        queue[5].MediaItem.Id.ShouldBe(103);
        queue[5].FillerKind.ShouldBe(FillerKind.PostRoll);
    }

    private static Movie TestMovie(int id, TimeSpan duration, DateTime aired) =>
        new()
        {
            Id = id,
            MovieMetadata = [new MovieMetadata { ReleaseDate = aired }],
            MediaVersions = [new MediaVersion { Duration = duration }]
        };

    private static Dictionary<CollectionKey, IMediaCollectionEnumerator> CreateEnumerators(
        ProgramScheduleItem scheduleItem,
        List<MediaItem> items) =>
        new()
        {
            {
                CollectionKey.ForScheduleItem(scheduleItem),
                new ChronologicalMediaCollectionEnumerator(items, new CollectionEnumeratorState())
            }
        };

    private static PlayoutBuilderState StartState(
        IScheduleItemsEnumerator scheduleItemsEnumerator,
        DateTimeOffset currentTime) =>
        new(
            1,
            scheduleItemsEnumerator,
            Option<int>.None,
            Option<DateTimeOffset>.None,
            false,
            false,
            1,
            currentTime);
}
