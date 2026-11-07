using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Core.Scheduling.YamlScheduling;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class RerunMediaFilterTests
{
    private DateTimeOffset _now;
    private List<MediaItem> _allMediaItems;

    [SetUp]
    public void SetUp()
    {
        _now = new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);

        _allMediaItems =
        [
            CreateMovie(1, "Filme 1 - Recente (3 dias atrás)", TimeSpan.FromMinutes(90)),
            CreateMovie(2, "Filme 2 - Antigo (10 dias atrás)", TimeSpan.FromMinutes(100)),
            CreateMovie(3, "Filme 3 - Inédito (nunca exibido)", TimeSpan.FromMinutes(110))
        ];
    }

    [Test]
    public void FilterForRerun_With_3Day_History_And_7Day_Window_Should_Only_Select_Played_Items()
    {
        // Histórico de 3 dias atrás para o item 1 e 10 dias atrás para o item 2
        var history = new List<PlayoutHistory>
        {
            new()
            {
                Id = 1,
                When = _now.AddDays(-3).UtcDateTime,
                Finish = _now.AddDays(-3).AddHours(2).UtcDateTime,
                Details = JsonConvert.SerializeObject(new HistoryDetails.Details(1, null, null, null))
            },
            new()
            {
                Id = 2,
                When = _now.AddDays(-10).UtcDateTime,
                Finish = _now.AddDays(-10).AddHours(2).UtcDateTime,
                Details = JsonConvert.SerializeObject(new HistoryDetails.Details(2, null, null, null))
            }
        };

        // Janela de 7 dias: item 1 (3 dias) está dentro; item 2 (10 dias) está fora; item 3 nunca exibido
        List<MediaItem> reruns = RerunMediaFilter.FilterForRerun(
            _allMediaItems,
            history,
            _now,
            7,
            NullLogger.Instance);

        reruns.Count.ShouldBe(1);
        reruns[0].Id.ShouldBe(1);
    }

    [Test]
    public void FilterForRerun_Without_History_Should_Fallback_To_Normal_And_Not_Crash()
    {
        // Sem histórico (lista vazia)
        List<MediaItem> reruns = RerunMediaFilter.FilterForRerun(
            _allMediaItems,
            [],
            _now,
            7,
            NullLogger.Instance);

        // Fallback seguro: retorna todos os itens disponíveis e não lança exceção
        reruns.Count.ShouldBe(3);
        reruns.Select(m => m.Id).ShouldBe([1, 2, 3]);
    }

    [Test]
    public void FilterForRerun_With_Null_History_Should_Fallback_To_Normal_And_Not_Crash()
    {
        // Histórico nulo
        List<MediaItem> reruns = RerunMediaFilter.FilterForRerun(
            _allMediaItems,
            null,
            _now,
            7,
            NullLogger.Instance);

        // Fallback seguro: não trava e retorna todos os itens
        reruns.Count.ShouldBe(3);
        reruns.Select(m => m.Id).ShouldBe([1, 2, 3]);
    }

    [Test]
    public void FilterForRerun_With_History_Outside_Window_Should_Fallback_To_Normal_And_Not_Crash()
    {
        // Todos os itens no histórico foram exibidos há mais tempo que a janela (10 dias atrás com janela de 7)
        var history = new List<PlayoutHistory>
        {
            new()
            {
                Id = 2,
                When = _now.AddDays(-10).UtcDateTime,
                Finish = _now.AddDays(-10).AddHours(2).UtcDateTime,
                Details = JsonConvert.SerializeObject(new HistoryDetails.Details(2, null, null, null))
            }
        };

        List<MediaItem> reruns = RerunMediaFilter.FilterForRerun(
            _allMediaItems,
            history,
            _now,
            7,
            NullLogger.Instance);

        // Como nenhum item satisfaz a janela, cai no fallback seguro
        reruns.Count.ShouldBe(3);
        reruns.Select(m => m.Id).ShouldBe([1, 2, 3]);
    }

    [Test]
    public void FilterForRerun_With_Numeric_Details_Format_Should_Parse_Correctly()
    {
        // Histórico com details contendo o ID diretamente em texto ("1")
        var history = new List<PlayoutHistory>
        {
            new()
            {
                Id = 1,
                When = _now.AddDays(-2).UtcDateTime,
                Details = "1"
            }
        };

        List<MediaItem> reruns = RerunMediaFilter.FilterForRerun(
            _allMediaItems,
            history,
            _now,
            7,
            NullLogger.Instance);

        reruns.Count.ShouldBe(1);
        reruns[0].Id.ShouldBe(1);
    }

    [Test]
    public void ProgramScheduleItemScheduler_With_IsRerun_Should_Only_Schedule_Recent_Items()
    {
        var scheduler = new ProgramScheduleItemScheduler(NullLogger.Instance);
        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 1,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            IsRerun = true,
            RerunWindowDays = 7
        };

        var history = new List<PlayoutHistory>
        {
            new()
            {
                When = _now.AddDays(-3).UtcDateTime,
                Details = JsonConvert.SerializeObject(new HistoryDetails.Details(1, null, null, null))
            }
        };

        // Filtro de reprise nativa aplicado à coleção candidata
        List<MediaItem> candidateItems = ProgramScheduleItemScheduler.FilterForRerun(
            _allMediaItems,
            history,
            _now,
            scheduleItem.RerunWindowDays,
            NullLogger.Instance);

        candidateItems.Count.ShouldBe(1);
        candidateItems[0].Id.ShouldBe(1);

        var enumerators = new Dictionary<CollectionKey, IMediaCollectionEnumerator>
        {
            {
                CollectionKey.ForScheduleItem(scheduleItem),
                new ChronologicalMediaCollectionEnumerator(candidateItems, new CollectionEnumeratorState())
            }
        };

        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        var state = new PlayoutBuilderState(
            1,
            scheduleEnumerator,
            Option<int>.None,
            Option<DateTimeOffset>.None,
            false,
            false,
            1,
            _now);

        PlayoutSchedulerResult result = scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            _now.AddHours(4),
            new Random(42),
            CancellationToken.None);

        result.PlayoutItems.Count.ShouldBe(1);
        result.PlayoutItems[0].MediaItemId.ShouldBe(1);
    }

    [Test]
    public void ProgramScheduleItemScheduler_With_IsRerun_And_No_History_Should_Fallback_And_Not_Crash()
    {
        var scheduler = new ProgramScheduleItemScheduler(NullLogger.Instance);
        var scheduleItem = new ProgramScheduleItem
        {
            Id = 1,
            Index = 0,
            StartType = StartType.Dynamic,
            Count = 2,
            CollectionType = CollectionType.Collection,
            CollectionId = 1,
            PlaybackOrder = PlaybackOrder.Chronological,
            IsRerun = true,
            RerunWindowDays = 7
        };

        // Sem histórico: fallback para coleção completa
        List<MediaItem> candidateItems = ProgramScheduleItemScheduler.FilterForRerun(
            _allMediaItems,
            [],
            _now,
            scheduleItem.RerunWindowDays,
            NullLogger.Instance);

        candidateItems.Count.ShouldBe(3);

        var enumerators = new Dictionary<CollectionKey, IMediaCollectionEnumerator>
        {
            {
                CollectionKey.ForScheduleItem(scheduleItem),
                new ChronologicalMediaCollectionEnumerator(candidateItems, new CollectionEnumeratorState())
            }
        };

        var scheduleEnumerator = new OrderedScheduleItemsEnumerator([scheduleItem], new CollectionEnumeratorState());
        var state = new PlayoutBuilderState(
            1,
            scheduleEnumerator,
            Option<int>.None,
            Option<DateTimeOffset>.None,
            false,
            false,
            1,
            _now);

        PlayoutSchedulerResult result = scheduler.Schedule(
            state,
            enumerators,
            scheduleItem,
            null,
            _now.AddHours(4),
            new Random(42),
            CancellationToken.None);

        // Agendou normalmente sem travar
        result.PlayoutItems.Count.ShouldBe(2);
        result.PlayoutItems[0].MediaItemId.ShouldBe(1);
        result.PlayoutItems[1].MediaItemId.ShouldBe(2);
    }

    [Test]
    public async Task SequentialPlayoutBuilder_With_IsRerun_Should_Only_Schedule_Recent_Items()
    {
        IFileSystem fileSystem = Substitute.For<IFileSystem>();
        IConfigElementRepository config = Substitute.For<IConfigElementRepository>();
        config.GetValue<int>(ConfigElementKey.PlayoutDaysToBuild, Arg.Any<CancellationToken>())
            .Returns(LanguageExt.Prelude.Some(1));

        var playlistItem = new PlaylistItem
        {
            Id = 1,
            Index = 0,
            PlaylistId = 10,
            IsRerun = true,
            RerunWindowDays = 7,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemMap = new Dictionary<PlaylistItem, List<MediaItem>>
        {
            { playlistItem, _allMediaItems }
        };

        IMediaCollectionRepository mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetPlaylistItemMap(10, Arg.Any<CancellationToken>())
            .Returns(itemMap);

        ISequentialScheduleValidator validator = Substitute.For<ISequentialScheduleValidator>();

        var builder = new SequentialPlayoutBuilder(
            fileSystem,
            config,
            mediaCollectionRepo,
            validator,
            NullLogger<SequentialPlayoutBuilder>.Instance);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Number = "1", Name = "Canal Rerun" };
        var playout = new Playout
        {
            Id = 1,
            ChannelId = 1,
            Channel = channel,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = 10,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DaysToBuild = 1,
            Seed = 42
        };

        // Histórico de 3 dias atrás para o item 1 (dentro da janela de 7)
        var history = new List<PlayoutHistory>
        {
            new()
            {
                Id = 1,
                When = _now.AddDays(-3).UtcDateTime,
                Finish = _now.AddDays(-3).AddHours(2).UtcDateTime,
                Details = JsonConvert.SerializeObject(new HistoryDetails.Details(1, null, null, null))
            }
        };

        var referenceData = new PlayoutReferenceData(
            channel,
            [],
            null,
            [],
            history,
            TimeSpan.Zero);

        var buildResult = await builder.Build(
            _now,
            playout,
            referenceData,
            PlayoutBuildMode.Reset,
            CancellationToken.None);

        buildResult.IsRight.ShouldBeTrue();
        PlayoutBuildResult result = buildResult.RightToSeq().Single();

        // Apenas o item 1 (já exibido na janela) deve ser agendado
        result.AddedItems.Count.ShouldBeGreaterThan(0);
        result.AddedItems.All(i => i.MediaItemId == 1).ShouldBeTrue();
    }

    [Test]
    public async Task SequentialPlayoutBuilder_With_IsRerun_And_No_History_Should_Fallback_And_Not_Crash()
    {
        IFileSystem fileSystem = Substitute.For<IFileSystem>();
        IConfigElementRepository config = Substitute.For<IConfigElementRepository>();
        config.GetValue<int>(ConfigElementKey.PlayoutDaysToBuild, Arg.Any<CancellationToken>())
            .Returns(LanguageExt.Prelude.Some(1));

        var playlistItem = new PlaylistItem
        {
            Id = 1,
            Index = 0,
            PlaylistId = 10,
            IsRerun = true,
            RerunWindowDays = 7,
            PlaybackOrder = PlaybackOrder.Chronological
        };

        var itemMap = new Dictionary<PlaylistItem, List<MediaItem>>
        {
            { playlistItem, _allMediaItems }
        };

        IMediaCollectionRepository mediaCollectionRepo = Substitute.For<IMediaCollectionRepository>();
        mediaCollectionRepo.GetPlaylistItemMap(10, Arg.Any<CancellationToken>())
            .Returns(itemMap);

        ISequentialScheduleValidator validator = Substitute.For<ISequentialScheduleValidator>();

        var builder = new SequentialPlayoutBuilder(
            fileSystem,
            config,
            mediaCollectionRepo,
            validator,
            NullLogger<SequentialPlayoutBuilder>.Instance);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Number = "1", Name = "Canal Fallback" };
        var playout = new Playout
        {
            Id = 1,
            ChannelId = 1,
            Channel = channel,
            SourceKind = ProgramScheduleSourceKind.Playlist,
            SourceId = 10,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DaysToBuild = 1,
            Seed = 42
        };

        // Sem histórico: lista vazia
        var referenceData = new PlayoutReferenceData(
            channel,
            [],
            null,
            [],
            [],
            TimeSpan.Zero);

        var buildResult = await builder.Build(
            _now,
            playout,
            referenceData,
            PlayoutBuildMode.Reset,
            CancellationToken.None);

        buildResult.IsRight.ShouldBeTrue();
        PlayoutBuildResult result = buildResult.RightToSeq().Single();

        // Fallback: todos os itens da playlist são agendados e o builder não trava
        result.AddedItems.Count.ShouldBe(3);
        result.AddedItems.Select(i => i.MediaItemId).ShouldBe([1, 2, 3]);
    }

    private static Movie CreateMovie(int id, string title, TimeSpan duration) =>
        new()
        {
            Id = id,
            MovieMetadata = [new MovieMetadata { Title = title, ReleaseDate = new DateTime(2026, 1, 1) }],
            MediaVersions = [new MediaVersion { Duration = duration }]
        };
}
