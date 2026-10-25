using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class ProgramScheduleItemSchedulerTests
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
    public void Schedule_Count1_Should_Generate_Exactly_One_Item()
    {
        var item = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies = new List<MediaItem>
        {
            TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1)),
            TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)),
            TestMovie(3, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 3))
        };

        var enumerators = CreateEnumerators(item, movies);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([item], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            item,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        result.PlayoutItems.Count.ShouldBe(1);
        result.PlayoutItems[0].MediaItemId.ShouldBe(1);
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(30).UtcDateTime);
        result.State.CurrentTime.ShouldBe(startTime.AddMinutes(30));
    }

    [Test]
    public void Schedule_Count3_Should_Generate_Exactly_Three_Items()
    {
        var item = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 3,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies = new List<MediaItem>
        {
            TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1)),
            TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)),
            TestMovie(3, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 3)),
            TestMovie(4, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 4)),
            TestMovie(5, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 5))
        };

        var enumerators = CreateEnumerators(item, movies);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([item], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            item,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        result.PlayoutItems.Count.ShouldBe(3);
        result.PlayoutItems.Select(p => p.MediaItemId).ShouldBe([1, 2, 3]);
        result.State.CurrentTime.ShouldBe(startTime.AddMinutes(90));
    }

    [Test]
    public void Schedule_CountVazio_Should_Generate_All_Source_Items()
    {
        var item = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = null, // Count vazio = Flood
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies = new List<MediaItem>
        {
            TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1)),
            TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)),
            TestMovie(3, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 3)),
            TestMovie(4, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 4))
        };

        var enumerators = CreateEnumerators(item, movies);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([item], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            item,
            null,
            startTime.AddMinutes(120),
            _random,
            _cancellationToken);

        result.PlayoutItems.Count.ShouldBe(4);
        result.PlayoutItems.Select(p => p.MediaItemId).ShouldBe([1, 2, 3, 4]);
        result.State.CurrentTime.ShouldBe(startTime.AddMinutes(120));
    }

    [Test]
    public void Schedule_Dynamic_Encadeado_Should_Chain_Items_Without_Gaps()
    {
        var faixa1 = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var faixa2 = new ProgramScheduleItem
        {
            Id = 2,
            Index = 1,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 2,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var faixa3 = new ProgramScheduleItem
        {
            Id = 3,
            Index = 2,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 3,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies1 = new List<MediaItem> { TestMovie(1, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 1)) };
        var movies2 = new List<MediaItem> { TestMovie(2, TimeSpan.FromMinutes(45), new DateTime(2026, 1, 2)) };
        var movies3 = new List<MediaItem> { TestMovie(3, TimeSpan.FromMinutes(20), new DateTime(2026, 1, 3)) };

        var enumerators = new Dictionary<CollectionKey, IMediaCollectionEnumerator>
        {
            { CollectionKey.ForScheduleItem(faixa1), new ChronologicalMediaCollectionEnumerator(movies1, new CollectionEnumeratorState()) },
            { CollectionKey.ForScheduleItem(faixa2), new ChronologicalMediaCollectionEnumerator(movies2, new CollectionEnumeratorState()) },
            { CollectionKey.ForScheduleItem(faixa3), new ChronologicalMediaCollectionEnumerator(movies3, new CollectionEnumeratorState()) }
        };

        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([faixa1, faixa2, faixa3], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult r1 = _scheduler.Schedule(state, enumerators, faixa1, faixa2, startTime.AddHours(6), _random, _cancellationToken);
        PlayoutSchedulerResult r2 = _scheduler.Schedule(r1.State, enumerators, faixa2, faixa3, startTime.AddHours(6), _random, _cancellationToken);
        PlayoutSchedulerResult r3 = _scheduler.Schedule(r2.State, enumerators, faixa3, null, startTime.AddHours(6), _random, _cancellationToken);

        r1.PlayoutItems[0].Start.ShouldBe(new DateTime(2026, 10, 25, 10, 0, 0, DateTimeKind.Utc));
        r1.PlayoutItems[0].Finish.ShouldBe(new DateTime(2026, 10, 25, 10, 30, 0, DateTimeKind.Utc));

        r2.PlayoutItems[0].Start.ShouldBe(r1.PlayoutItems[0].Finish);
        r2.PlayoutItems[0].Finish.ShouldBe(new DateTime(2026, 10, 25, 11, 15, 0, DateTimeKind.Utc));

        r3.PlayoutItems[0].Start.ShouldBe(r2.PlayoutItems[0].Finish);
        r3.PlayoutItems[0].Finish.ShouldBe(new DateTime(2026, 10, 25, 11, 35, 0, DateTimeKind.Utc));
    }

    [Test]
    public void Schedule_Fixed_20h_Estourada_WaitUntilNext_Should_Wait_For_Current_To_Finish()
    {
        // Faixa 1 starts at 19:30 with 45 min movie -> would naturally finish at 20:15
        DateTimeOffset start1930 = Local(2026, 10, 25, 19, 30, 0);

        var faixa1 = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var faixa2 = new ProgramScheduleItem
        {
            Id = 2,
            Index = 1,
            StartType = StartType.Fixed,
            StartTime = TimeSpan.FromHours(20), // 20:00
            FixedStartTimeBehavior = FixedStartTimeBehavior.WaitUntilNext,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 2,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies1 = new List<MediaItem> { TestMovie(1, TimeSpan.FromMinutes(45), new DateTime(2026, 1, 1)) };
        var movies2 = new List<MediaItem> { TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)) };

        var enumerators = new Dictionary<CollectionKey, IMediaCollectionEnumerator>
        {
            { CollectionKey.ForScheduleItem(faixa1), new ChronologicalMediaCollectionEnumerator(movies1, new CollectionEnumeratorState()) },
            { CollectionKey.ForScheduleItem(faixa2), new ChronologicalMediaCollectionEnumerator(movies2, new CollectionEnumeratorState()) }
        };

        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([faixa1, faixa2], new CollectionEnumeratorState());
        var state = StartState(scheduleEnumerator, start1930);

        // Schedule faixa 1 with nextScheduleItem = faixa 2
        PlayoutSchedulerResult r1 = _scheduler.Schedule(state, enumerators, faixa1, faixa2, start1930.AddHours(6), _random, _cancellationToken);
        r1.PlayoutItems[0].Finish.ShouldBe(start1930.AddMinutes(45).UtcDateTime);
        r1.State.CurrentTime.ShouldBe(start1930.AddMinutes(45));

        // Schedule faixa 2
        PlayoutSchedulerResult r2 = _scheduler.Schedule(r1.State, enumerators, faixa2, null, start1930.AddHours(6), _random, _cancellationToken);

        // Faixa 2 waited for Faixa 1 to finish and starts at 20:15
        r2.PlayoutItems[0].Start.ShouldBe(start1930.AddMinutes(45).UtcDateTime);
    }

    [Test]
    public void Schedule_Fixed_20h_Estourada_CutOffCurrent_Should_Cut_Previous_At_Exact_Second()
    {
        // Faixa 1 starts at 19:30 with 45 min movie -> would naturally finish at 20:15
        DateTimeOffset start1930 = Local(2026, 10, 25, 19, 30, 0);
        DateTimeOffset fixed2000 = Local(2026, 10, 25, 20, 0, 0);

        var faixa1 = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var faixa2 = new ProgramScheduleItem
        {
            Id = 2,
            Index = 1,
            StartType = StartType.Fixed,
            StartTime = TimeSpan.FromHours(20), // 20:00
            FixedStartTimeBehavior = FixedStartTimeBehavior.CutOffCurrent,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 2,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies1 = new List<MediaItem> { TestMovie(1, TimeSpan.FromMinutes(45), new DateTime(2026, 1, 1)) };
        var movies2 = new List<MediaItem> { TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)) };

        var enumerators = new Dictionary<CollectionKey, IMediaCollectionEnumerator>
        {
            { CollectionKey.ForScheduleItem(faixa1), new ChronologicalMediaCollectionEnumerator(movies1, new CollectionEnumeratorState()) },
            { CollectionKey.ForScheduleItem(faixa2), new ChronologicalMediaCollectionEnumerator(movies2, new CollectionEnumeratorState()) }
        };

        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([faixa1, faixa2], new CollectionEnumeratorState());
        var state = StartState(scheduleEnumerator, start1930);

        // Schedule faixa 1 with nextScheduleItem = faixa 2 (CutOffCurrent)
        PlayoutSchedulerResult r1 = _scheduler.Schedule(state, enumerators, faixa1, faixa2, start1930.AddHours(6), _random, _cancellationToken);

        // Faixa 1 item was cut off at exactly 20:00 (OutPoint = 30 minutes, Finish = 20:00)
        r1.PlayoutItems[0].Finish.ShouldBe(fixed2000.UtcDateTime);
        r1.PlayoutItems[0].OutPoint.ShouldBe(TimeSpan.FromMinutes(30));
        r1.State.CurrentTime.ShouldBe(fixed2000);

        // Schedule faixa 2
        PlayoutSchedulerResult r2 = _scheduler.Schedule(r1.State, enumerators, faixa2, null, start1930.AddHours(6), _random, _cancellationToken);

        // Faixa 2 starts exactly at 20:00
        r2.PlayoutItems[0].Start.ShouldBe(fixed2000.UtcDateTime);
    }

    [Test]
    public void Schedule_FixedTimeBlock_60min_With_45min_Content_Reports_15min_Folga()
    {
        var item = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            DurationMode = ScheduleItemDurationMode.FixedTimeBlock,
            TargetDuration = TimeSpan.FromMinutes(60),
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movies = new List<MediaItem>
        {
            TestMovie(1, TimeSpan.FromMinutes(45), new DateTime(2026, 1, 1)),
            TestMovie(2, TimeSpan.FromMinutes(30), new DateTime(2026, 1, 2)) // 30 min does not fit in remaining 15 min
        };

        var enumerators = CreateEnumerators(item, movies);
        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([item], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
        var state = StartState(scheduleEnumerator, startTime);

        PlayoutSchedulerResult result = _scheduler.Schedule(
            state,
            enumerators,
            item,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // Exactly 1 item of 45 min scheduled
        result.PlayoutItems.Count.ShouldBe(1);
        result.PlayoutItems[0].Start.ShouldBe(startTime.UtcDateTime);
        result.PlayoutItems[0].Finish.ShouldBe(startTime.AddMinutes(45).UtcDateTime);

        // Folga of 15 min reported in result and marked in GuideFinish
        result.Folga.ShouldBe(TimeSpan.FromMinutes(15));
        result.RemainingDuration.ShouldBe(TimeSpan.FromMinutes(15));
        result.PlayoutItems[0].GuideFinish.ShouldBe(startTime.AddMinutes(60).UtcDateTime);

        // CurrentTime is at the finish of content, and the folga of 15 min is marked up to GuideFinish
        result.State.CurrentTime.UtcDateTime.ShouldBe(startTime.AddMinutes(45).UtcDateTime);
        (result.PlayoutItems[0].GuideFinish.Value - result.PlayoutItems[0].Finish).ShouldBe(TimeSpan.FromMinutes(15));
    }

    [Test]
    public void Schedule_RespectMediaSkipChapters_True_Reduces_Duration()
    {
        var itemWithSkip = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            RespectMediaSkipChapters = true,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemWithoutSkip = new ProgramScheduleItem
        {
            Id = 2,
            Index = 1,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 2,
            RespectMediaSkipChapters = false,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var movie = TestMovie(1, TimeSpan.FromMinutes(50), new DateTime(2026, 1, 1));
        movie.MediaSkips =
        [
            new MediaSkip
            {
                Kind = MediaSkipKind.Intro,
                Start = TimeSpan.FromMinutes(0),
                End = TimeSpan.FromMinutes(5) // 5 min skip
            }
        ];
        movie.ShowIntro = false; // force skip Intro

        var movies = new List<MediaItem> { movie };

        var enum1 = CreateEnumerators(itemWithSkip, movies);
        var schedEnum1 = new OrderedScheduleItemsEnumerator([itemWithSkip], new CollectionEnumeratorState());
        DateTimeOffset startTime = new DateTimeOffset(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);

        PlayoutSchedulerResult r1 = _scheduler.Schedule(
            StartState(schedEnum1, startTime),
            enum1,
            itemWithSkip,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // With RespectMediaSkipChapters = true, effective duration is 50 - 5 = 45 min
        (r1.PlayoutItems[0].Finish - r1.PlayoutItems[0].Start).ShouldBe(TimeSpan.FromMinutes(45));

        var enum2 = CreateEnumerators(itemWithoutSkip, movies);
        var schedEnum2 = new OrderedScheduleItemsEnumerator([itemWithoutSkip], new CollectionEnumeratorState());

        PlayoutSchedulerResult r2 = _scheduler.Schedule(
            StartState(schedEnum2, startTime),
            enum2,
            itemWithoutSkip,
            null,
            startTime.AddHours(6),
            _random,
            _cancellationToken);

        // With RespectMediaSkipChapters = false, original duration is 50 min
        (r2.PlayoutItems[0].Finish - r2.PlayoutItems[0].Start).ShouldBe(TimeSpan.FromMinutes(50));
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

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute, int second)
    {
        var unspecified = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, TimeZoneInfo.Local.GetUtcOffset(unspecified));
    }
}
