using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Scheduling;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Scheduling;

[TestFixture]
public class DirectSourcePlayoutBuilderTests
{
    private IMediaCollectionRepository _mediaCollectionRepository;
    private ILogger<DirectSourcePlayoutBuilder> _logger;
    private DirectSourcePlayoutBuilder _builder;

    [SetUp]
    public void SetUp()
    {
        _mediaCollectionRepository = Substitute.For<IMediaCollectionRepository>();
        _logger = Substitute.For<ILogger<DirectSourcePlayoutBuilder>>();
        _builder = new DirectSourcePlayoutBuilder(_mediaCollectionRepository, _logger);
    }

    [Test]
    public async Task Build_Should_Return_Empty_When_SourceId_Is_Null()
    {
        var playout = new Playout
        {
            Id = 1,
            SourceId = null
        };

        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            DateTimeOffset.UtcNow,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task Build_Should_Generate_Continuous_Items_Until_TargetEnd()
    {
        var movie1 = new Movie
        {
            Id = 101,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 102,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(2) } }
        };

        var items = new List<MediaItem> { movie1, movie2 };
        _mediaCollectionRepository.GetItems(42).Returns(items);

        var playout = new Playout
        {
            Id = 2,
            SourceId = 42,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1 // 24 horas
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Reset,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            buildResult.ClearItems.ShouldBeTrue();

            // Total de horas deve cobrir pelo menos 24h
            var totalDuration = buildResult.AddedItems.Last().Finish - start.UtcDateTime;
            totalDuration.TotalHours.ShouldBeGreaterThanOrEqualTo(24);

            // Continuidade temporal: cada item começa exatamente quando o anterior termina
            for (int i = 1; i < buildResult.AddedItems.Count; i++)
            {
                buildResult.AddedItems[i].Start.ShouldBe(buildResult.AddedItems[i - 1].Finish);
            }
        }
    }

    [Test]
    public async Task Build_Should_Stop_After_One_Pass_When_DeliveryMode_Is_PlayOnce()
    {
        var movie1 = new Movie
        {
            Id = 201,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 202,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };

        var items = new List<MediaItem> { movie1, movie2 };
        _mediaCollectionRepository.GetItems(50).Returns(items);

        var playout = new Playout
        {
            Id = 3,
            SourceId = 50,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DaysToBuild = 5
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            // No modo PlayOnce, apenas 2 itens devem ser adicionados (sem looping infinito)
            buildResult.AddedItems.Count.ShouldBe(2);
            buildResult.AddedItems[0].MediaItemId.ShouldBe(201);
            buildResult.AddedItems[1].MediaItemId.ShouldBe(202);
        }
    }

    [Test]
    public async Task Build_Should_Continue_Sequentially_When_PlaybackOrder_Is_Sequencial()
    {
        var movie1 = new Movie
        {
            Id = 301,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 302,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };

        var items = new List<MediaItem> { movie1, movie2 };
        _mediaCollectionRepository.GetItems(60).Returns(items);

        var playout = new Playout
        {
            Id = 4,
            SourceId = 60,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        // O último item tocado foi o movie1 (301), então deve continuar a partir do movie2 (302)
        var existingItem = new PlayoutItem
        {
            MediaItemId = 301,
            Start = start.AddHours(-1).UtcDateTime,
            Finish = start.UtcDateTime
        };
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [existingItem], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            // O primeiro item adicionado deve ser o 302 (o próximo sequencial)
            buildResult.AddedItems[0].MediaItemId.ShouldBe(302);
        }
    }

    [Test]
    public async Task Build_Should_Shuffle_Items_When_PlaybackOrder_Is_Aleatorio()
    {
        var movies = Enumerable.Range(1, 10).Select(i => new Movie
        {
            Id = 400 + i,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        }).Cast<MediaItem>().ToList();

        _mediaCollectionRepository.GetItems(70).Returns(movies);

        var playout = new Playout
        {
            Id = 5,
            SourceId = 70,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Aleatorio,
            Seed = 42,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThanOrEqualTo(10);
            var first10Ids = buildResult.AddedItems.Take(10).Map(i => i.MediaItemId).ToList();
            var originalIds = movies.Map(m => m.Id).ToList();

            first10Ids.ShouldNotBe(originalIds);
            first10Ids.OrderBy(id => id).ToList().ShouldBe(originalIds);
        }
    }

    [Test]
    public async Task Build_Should_Generate_Items_For_Library_SourceKind()
    {
        var movie1 = new Movie
        {
            Id = 601,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };
        var movie2 = new Movie
        {
            Id = 602,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        };

        var items = new List<MediaItem> { movie1, movie2 };
        _mediaCollectionRepository.GetItemsFromLibrary(80).Returns(items);

        var playout = new Playout
        {
            Id = 6,
            SourceId = 80,
            SourceKind = ProgramScheduleSourceKind.Library,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(
            start,
            playout,
            referenceData,
            PlayoutBuildMode.Continue,
            CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        foreach (PlayoutBuildResult buildResult in result.RightToSeq())
        {
            buildResult.AddedItems.Count.ShouldBeGreaterThan(0);
            buildResult.AddedItems[0].MediaItemId.ShouldBe(601);
            buildResult.AddedItems[1].MediaItemId.ShouldBe(602);
        }
    }

    [Test]
    public async Task Build_Sequential_Across_3_Consecutive_Runs_Should_Continue_From_Previous_Index()
    {
        // Lista de 5 filmes em ordem
        var movies = Enumerable.Range(1, 5).Select(i => new Movie
        {
            Id = 700 + i,
            MediaVersions = new List<MediaVersion> { new() { Duration = TimeSpan.FromHours(1) } }
        }).Cast<MediaItem>().ToList();

        _mediaCollectionRepository.GetItems(99).Returns(movies);

        var playout = new Playout
        {
            Id = 7,
            SourceId = 99,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var emptyRef = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        // Execução 1: Inicia do zero
        var res1 = await _builder.Build(start, playout, emptyRef, PlayoutBuildMode.Reset, CancellationToken.None);
        res1.IsRight.ShouldBeTrue();
        var items1 = res1.RightToSeq().Head().AddedItems;
        items1.Count.ShouldBeGreaterThan(0);
        items1[0].MediaItemId.ShouldBe(701); // Primeiro item: 701
        var lastItem1 = items1.Last();

        // Execução 2: Continua após o último item da Execução 1
        var nextStart2 = new DateTimeOffset(lastItem1.Finish, TimeSpan.Zero);
        var ref2 = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [lastItem1], null, [], [], TimeSpan.Zero);
        var res2 = await _builder.Build(nextStart2, playout, ref2, PlayoutBuildMode.Continue, CancellationToken.None);
        res2.IsRight.ShouldBeTrue();
        var items2 = res2.RightToSeq().Head().AddedItems;
        items2.Count.ShouldBeGreaterThan(0);
        int expectedIndex2 = (movies.FindIndex(m => m.Id == lastItem1.MediaItemId) + 1) % movies.Count;
        items2[0].MediaItemId.ShouldBe(movies[expectedIndex2].Id);
        var lastItem2 = items2.Last();

        // Execução 3: Continua após o último item da Execução 2
        var nextStart3 = new DateTimeOffset(lastItem2.Finish, TimeSpan.Zero);
        var ref3 = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [lastItem2], null, [], [], TimeSpan.Zero);
        var res3 = await _builder.Build(nextStart3, playout, ref3, PlayoutBuildMode.Continue, CancellationToken.None);
        res3.IsRight.ShouldBeTrue();
        var items3 = res3.RightToSeq().Head().AddedItems;
        items3.Count.ShouldBeGreaterThan(0);
        int expectedIndex3 = (movies.FindIndex(m => m.Id == lastItem2.MediaItemId) + 1) % movies.Count;
        items3[0].MediaItemId.ShouldBe(movies[expectedIndex3].Id);
    }

    [Test]
    public async Task Build_PlayOnce_With_3_Items_Should_Complete_Generate_3_Items_And_Set_CompletedAt()
    {
        var movies = new List<MediaItem>
        {
            new Movie { Id = 801, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] },
            new Movie { Id = 802, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] },
            new Movie { Id = 803, MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }] }
        };

        _mediaCollectionRepository.GetItems(100).Returns(movies);

        var playout = new Playout
        {
            Id = 8,
            SourceId = 100,
            SourceKind = ProgramScheduleSourceKind.Collection,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            DaysToBuild = 5,
            CompletedAt = null
        };

        var start = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        var buildResult = result.RightToSeq().Head();

        // Deve gerar exatamente os 3 itens
        buildResult.AddedItems.Count.ShouldBe(3);
        buildResult.AddedItems[0].MediaItemId.ShouldBe(801);
        buildResult.AddedItems[1].MediaItemId.ShouldBe(802);
        buildResult.AddedItems[2].MediaItemId.ShouldBe(803);

        // Deve marcar CompletedAt no término do 3º item
        playout.CompletedAt.ShouldNotBeNull();
        playout.CompletedAt.Value.ShouldBe(start.AddHours(3));
    }

    [Test]
    public async Task Build_Media_Loop_Should_Repeat_Single_File_Continuously_Across_Period()
    {
        var singleMovie = new Movie
        {
            Id = 901,
            MediaVersions = [new() { Duration = TimeSpan.FromHours(2) }]
        };

        _mediaCollectionRepository.GetMovie(901).Returns(new List<Movie> { singleMovie });

        var playout = new Playout
        {
            Id = 9,
            SourceId = 901,
            SourceKind = ProgramScheduleSourceKind.MediaItem,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            DaysToBuild = 1,
            CompletedAt = null
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        var buildResult = result.RightToSeq().Head();

        // 24 horas com itens de 2 horas = 12 itens contínuos
        buildResult.AddedItems.Count.ShouldBe(12);
        buildResult.AddedItems.All(i => i.MediaItemId == 901).ShouldBeTrue();

        // Não deve ser marcado como concluído pois é Loop
        playout.CompletedAt.ShouldBeNull();
    }

    [Test]
    public async Task Build_Media_PlayOnce_Should_Generate_Single_Item_And_Set_CompletedAt()
    {
        var singleMovie = new Movie
        {
            Id = 902,
            MediaVersions = [new() { Duration = TimeSpan.FromHours(2) }]
        };

        _mediaCollectionRepository.GetMovie(902).Returns(new List<Movie> { singleMovie });

        var playout = new Playout
        {
            Id = 10,
            SourceId = 902,
            SourceKind = ProgramScheduleSourceKind.MediaItem,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            DaysToBuild = 1,
            CompletedAt = null
        };

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(new Channel(Guid.NewGuid()), [], null, [], [], TimeSpan.Zero);

        var result = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        var buildResult = result.RightToSeq().Head();

        // Deve gerar exatamente 1 item
        buildResult.AddedItems.Count.ShouldBe(1);
        buildResult.AddedItems[0].MediaItemId.ShouldBe(902);

        // Deve marcar CompletedAt
        playout.CompletedAt.ShouldNotBeNull();
        playout.CompletedAt.Value.ShouldBe(start.AddHours(2));
    }

    [Test]
    public async Task Build_Sequential_With_Daily_Window_Across_2_Days_Should_Continue_From_Next_Item_On_Day_2()
    {
        // 6 itens de 45 minutos cada
        var movies = Enumerable.Range(1, 6).Select(i => new Movie
        {
            Id = 500 + i,
            MediaVersions = [new() { Duration = TimeSpan.FromMinutes(45) }]
        }).Cast<MediaItem>().ToList();

        _mediaCollectionRepository.GetItemsFromLibrary(77).Returns(movies);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Name = "Canal Janela" };
        var playout = new Playout
        {
            Id = 77,
            ChannelId = 1,
            Channel = channel,
            SourceId = 77,
            SourceKind = ProgramScheduleSourceKind.Library,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DailyStartTime = new TimeSpan(14, 0, 0),
            DailyEndTime = new TimeSpan(16, 0, 0),
            DaysToBuild = 2
        };

        var start = new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero, new[] { playout });

        var result = await _builder.Build(start, playout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        var buildResult = result.RightToSeq().Head();

        // Dia 1 (14:00 às 16:00 = 120 min):
        // Item 1 (45m): 14:00 - 14:45
        // Item 2 (45m): 14:45 - 15:30
        // Item 3 (45m): 15:30 - 16:15 (atinge o fim da janela)
        // Dia 2 (14:00 às 16:00):
        // Deve retomar do Item 4 (504)!
        // Item 4 (45m): 14:00 - 14:45
        // Item 5 (45m): 14:45 - 15:30
        // Item 6 (45m): 15:30 - 16:15
        buildResult.AddedItems.Count.ShouldBe(6);

        // Dia 1
        buildResult.AddedItems[0].MediaItemId.ShouldBe(501);
        buildResult.AddedItems[0].StartOffset.ShouldBe(new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero));
        buildResult.AddedItems[1].MediaItemId.ShouldBe(502);
        buildResult.AddedItems[2].MediaItemId.ShouldBe(503);

        // Dia 2: continua no item seguinte (504) às 14:00 do dia 2
        buildResult.AddedItems[3].StartOffset.ShouldBe(new DateTimeOffset(2026, 6, 2, 14, 0, 0, TimeSpan.Zero));
        buildResult.AddedItems[3].MediaItemId.ShouldBe(504);
        buildResult.AddedItems[4].MediaItemId.ShouldBe(505);
        buildResult.AddedItems[5].MediaItemId.ShouldBe(506);
    }

    [Test]
    public async Task Build_MonFri_Playout_Should_Not_Generate_Items_On_24_Dec_When_Overridden_By_Specific_Date_Playout()
    {
        // 20 itens de 1 hora cada
        var movies = Enumerable.Range(1, 20).Select(i => new Movie
        {
            Id = 600 + i,
            MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }]
        }).Cast<MediaItem>().ToList();

        _mediaCollectionRepository.GetItemsFromLibrary(88).Returns(movies);

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Name = "Canal Natal" };

        // Playout 1: Seg-Sex (Nível 2)
        var monFriPlayout = new Playout
        {
            Id = 88,
            ChannelId = 1,
            Channel = channel,
            SourceId = 88,
            SourceKind = ProgramScheduleSourceKind.Library,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            PlaybackOrder = PlayoutPlaybackOrder.Sequencial,
            CalendarMode = PlayoutCalendarMode.DiasDaSemana,
            CalendarRules =
            [
                new PlayoutCalendarRule
                {
                    Index = 0,
                    DaysOfWeek = CalendarDayOfWeek.Monday | CalendarDayOfWeek.Tuesday | CalendarDayOfWeek.Wednesday |
                                 CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday
                }
            ],
            DaysToBuild = 3
        };

        // Playout 2: 24/12/2026 (Nível 4, quinta-feira)
        var christmasEvePlayout = new Playout
        {
            Id = 99,
            ChannelId = 1,
            Channel = channel,
            CalendarMode = PlayoutCalendarMode.DatasEspecificas,
            CalendarRules =
            [
                new PlayoutCalendarRule
                {
                    Index = 0,
                    StartDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc)
                }
            ]
        };

        var allPlayouts = new[] { monFriPlayout, christmasEvePlayout };

        // Construir Playout 1 cobrindo de 23/12/2026 a 26/12/2026 (quarta a sábado)
        var start = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
        var referenceData = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero, allPlayouts);

        var result = await _builder.Build(start, monFriPlayout, referenceData, PlayoutBuildMode.Reset, CancellationToken.None);

        result.IsRight.ShouldBeTrue();
        var buildResult = result.RightToSeq().Head();

        buildResult.AddedItems.ShouldNotBeEmpty();

        // 23/12 (quarta-feira): deve ter itens
        buildResult.AddedItems.Any(i => i.Start.Date == new DateTime(2026, 12, 23)).ShouldBeTrue();

        // 24/12 (quinta-feira, suprimido pelo playout de Nível 4): NÃO deve ter nenhum item!
        buildResult.AddedItems.Any(i => i.Start.Date == new DateTime(2026, 12, 24)).ShouldBeFalse();

        // 25/12 (sexta-feira): deve ter itens
        buildResult.AddedItems.Any(i => i.Start.Date == new DateTime(2026, 12, 25)).ShouldBeTrue();
    }

    [Test]
    public async Task Build_Loop_Always_Active_Should_Start_30_Minutes_After_PlayOnce_Completes()
    {
        // Playout 1: PlayOnce de 30 min
        var movie30Min = new Movie
        {
            Id = 701,
            MediaVersions = [new() { Duration = TimeSpan.FromMinutes(30) }]
        };
        _mediaCollectionRepository.GetMovie(701).Returns(new List<Movie> { movie30Min });

        var channel = new Channel(Guid.NewGuid()) { Id = 1, Name = "Canal PlayOnce Loop" };

        var playOncePlayout = new Playout
        {
            Id = 1,
            ChannelId = 1,
            Channel = channel,
            SourceId = 701,
            SourceKind = ProgramScheduleSourceKind.MediaItem,
            DeliveryMode = PlayoutDeliveryMode.PlayOnce,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DaysToBuild = 1
        };

        var start = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var refDataPlayOnce = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero, new[] { playOncePlayout });

        var resPlayOnce = await _builder.Build(start, playOncePlayout, refDataPlayOnce, PlayoutBuildMode.Reset, CancellationToken.None);
        resPlayOnce.IsRight.ShouldBeTrue();
        playOncePlayout.CompletedAt.ShouldBe(new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero));

        // Playout 2: Loop Sempre Ativo
        var movie1Hour = new Movie
        {
            Id = 702,
            MediaVersions = [new() { Duration = TimeSpan.FromHours(1) }]
        };
        _mediaCollectionRepository.GetItemsFromLibrary(200).Returns(new List<MediaItem> { movie1Hour });

        var loopPlayout = new Playout
        {
            Id = 2,
            ChannelId = 1,
            Channel = channel,
            SourceId = 200,
            SourceKind = ProgramScheduleSourceKind.Library,
            DeliveryMode = PlayoutDeliveryMode.Loop,
            CalendarMode = PlayoutCalendarMode.SempreAtivo,
            DaysToBuild = 1
        };

        var allPlayouts = new[] { playOncePlayout, loopPlayout };
        var refDataLoop = new PlayoutReferenceData(channel, [], null, [], [], TimeSpan.Zero, allPlayouts);

        var resLoop = await _builder.Build(start, loopPlayout, refDataLoop, PlayoutBuildMode.Reset, CancellationToken.None);
        resLoop.IsRight.ShouldBeTrue();
        var buildLoop = resLoop.RightToSeq().Head();

        buildLoop.AddedItems.ShouldNotBeEmpty();
        // O primeiro item do Loop deve começar exatamente 30 minutos depois (12:30:00 UTC)!
        buildLoop.AddedItems[0].Start.ShouldBe(new DateTime(2026, 6, 1, 12, 30, 0, DateTimeKind.Utc));
    }
}
