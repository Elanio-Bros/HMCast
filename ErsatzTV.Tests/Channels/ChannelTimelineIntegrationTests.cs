using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Domain.Filler;
using ErsatzTV.Core.Domain.Scheduling;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Channels;

[TestFixture]
public class ChannelTimelineIntegrationTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private GetChannelTimelineHandler _handler;

    private Channel _testChannel;
    private Movie _movie1;
    private Movie _movie2;
    private Movie _movie3;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();

        TvContext.IsSqlite = true;
        TvContext.LastInsertedRowId = "last_insert_rowid()";
        TvContext.CaseInsensitiveCollation = "NOCASE";

        _contextOptions = new DbContextOptionsBuilder<TvContext>()
            .UseSqlite(_connection)
            .Options;

        _contextFactory = new TestDbContextFactory(_contextOptions);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        var resolution = new Resolution { Id = 1, Name = "1920x1080", Width = 1920, Height = 1080 };
        await dbContext.Resolutions.AddAsync(resolution);

        var ffmpegProfile = new FFmpegProfile
        {
            Id = 1,
            Name = "Test 1080p Profile",
            ResolutionId = 1,
            ThreadCount = 0
        };
        await dbContext.FFmpegProfiles.AddAsync(ffmpegProfile);

        _testChannel = new Channel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1.1",
            Name = "Test Unified Channel",
            FFmpegProfileId = 1,
            Mode = ChannelMode.Television
        };
        await dbContext.Channels.AddAsync(_testChannel);

        var mediaSource = new LocalMediaSource();
        var library = new LocalLibrary
        {
            Name = "Test Library",
            MediaKind = LibraryMediaKind.Movies,
            MediaSource = mediaSource
        };
        var libraryPath = new LibraryPath { Path = "/media/movies", Library = library };
        await dbContext.LocalMediaSources.AddAsync(mediaSource);
        await dbContext.LocalLibraries.AddAsync(library);
        await dbContext.LibraryPaths.AddAsync(libraryPath);

        _movie1 = new Movie
        {
            LibraryPath = libraryPath,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Movie Alpha" } }
        };
        _movie2 = new Movie
        {
            LibraryPath = libraryPath,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Movie Beta" } }
        };
        _movie3 = new Movie
        {
            LibraryPath = libraryPath,
            MovieMetadata = new List<MovieMetadata> { new() { Title = "Movie Gamma" } }
        };

        await dbContext.Movies.AddRangeAsync(_movie1, _movie2, _movie3);
        await dbContext.SaveChangesAsync();

        _handler = new GetChannelTimelineHandler(new ChannelRepository(_contextFactory), new PlayoutRepository(_contextFactory));
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_connection != null)
        {
            await _connection.CloseAsync();
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task ChannelTimeline_Integration_Consistency_50_Sample_Points_Over_3_Days()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var from = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(3);

        int channelId = _testChannel.Id;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            // Playout 1: Nível 1 (Sempre Ativo, Loop)
            var p1 = new Playout
            {
                Id = 1,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
                SourceKind = ProgramScheduleSourceKind.Collection
            };

            // Playout 2: Nível 2 (Dias da Semana: Quinta e Sexta 14:00 às 18:00, CortarNoHorario)
            var p2 = new Playout
            {
                Id = 2,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DiasDaSemana,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.CortarNoHorario,
                DailyStartTime = TimeSpan.FromHours(14),
                DailyEndTime = TimeSpan.FromHours(18),
                SourceKind = ProgramScheduleSourceKind.Playlist,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new()
                    {
                        DaysOfWeek = CalendarDayOfWeek.Thursday | CalendarDayOfWeek.Friday,
                        DailyStartTime = TimeSpan.FromHours(14),
                        DailyEndTime = TimeSpan.FromHours(18)
                    }
                }
            };

            // Playout 3: Nível 4 (Data Específica: 24/12/2026 dia inteiro)
            var p3 = new Playout
            {
                Id = 3,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
                SourceKind = ProgramScheduleSourceKind.Schedule,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new()
                    {
                        StartDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc),
                        EndDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc)
                    }
                }
            };

            await db.Playouts.AddRangeAsync(p1, p2, p3);
            await db.SaveChangesAsync(cts.Token);

            int p1Id = p1.Id;
            int p2Id = p2.Id;
            int p3Id = p3.Id;

            // Itens de Playout 1: a cada 1 hora ao longo de 4 dias
            for (int h = -12; h < 96; h++)
            {
                DateTimeOffset itemStart = from.AddHours(h);
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p1Id,
                    MediaItemId = _movie1.Id,
                    Start = itemStart.UtcDateTime,
                    Finish = itemStart.AddHours(1).UtcDateTime,
                    CustomTitle = $"P1_Item_{h}",
                    FillerKind = FillerKind.None
                });
            }

            // Itens de Playout 2: 14:00 às 18:30 (cortado em 18:00)
            for (int d = 0; d < 2; d++)
            {
                DateTimeOffset baseDay = from.AddDays(d);
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p2Id,
                    MediaItemId = _movie2.Id,
                    Start = baseDay.AddHours(14).UtcDateTime,
                    Finish = baseDay.AddHours(16).UtcDateTime,
                    CustomTitle = $"P2_Day{d}_Item1",
                    FillerKind = FillerKind.None
                });
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p2Id,
                    MediaItemId = _movie2.Id,
                    Start = baseDay.AddHours(16).UtcDateTime,
                    Finish = baseDay.AddHours(18).AddMinutes(30).UtcDateTime,
                    CustomTitle = $"P2_Day{d}_Item2",
                    FillerKind = FillerKind.None
                });
            }

            // Itens de Playout 3: a cada 2 horas no dia 24/12
            for (int h = 0; h < 24; h += 2)
            {
                DateTimeOffset itemStart = from.AddHours(h);
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p3Id,
                    MediaItemId = _movie3.Id,
                    Start = itemStart.UtcDateTime,
                    Finish = itemStart.AddHours(2).UtcDateTime,
                    CustomTitle = $"P3_Item_{h}",
                    FillerKind = FillerKind.None
                });
            }

            await db.SaveChangesAsync(cts.Token);
        }

        // Executar query MediatR da timeline
        var query = new GetChannelTimeline(channelId, from, to, PageNumber: 1, PageSize: 1000);
        PagedChannelTimelineViewModel result = await _handler.Handle(query, cts.Token);

        result.ShouldNotBeNull();
        result.TotalCount.ShouldBeGreaterThan(0);
        result.Items.Count.ShouldBe(result.TotalCount);

        // 1. Provar que nenhum instante tem dois itens sobrepostos e que a cobertura é contígua
        for (int i = 0; i < result.Items.Count - 1; i++)
        {
            result.Items[i].Finish.ShouldBe(result.Items[i + 1].Start);
            result.Items[i].Start.ShouldBeLessThan(result.Items[i].Finish);
        }

        // 2. Amostra de 50 instantes uniformemente distribuídos ao longo dos 3 dias
        double totalMinutes = (to - from).TotalMinutes;
        var samplePoints = new List<DateTimeOffset>();
        for (int s = 0; s < 50; s++)
        {
            double minuteOffset = (s * totalMinutes / 50.0) + 11.25;
            samplePoints.Add(from.AddMinutes(minuteOffset));
        }

        List<Playout> loadedPlayouts;
        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            loadedPlayouts = await db.Playouts
                .Include(p => p.CalendarRules)
                .Where(p => p.ChannelId == channelId)
                .ToListAsync(cts.Token);
        }

        int compared = 0;
        foreach (DateTimeOffset instant in samplePoints)
        {
            var covering = result.Items.Where(it => it.Start <= instant && it.Finish > instant).ToList();
            covering.Count.ShouldBe(1, $"Instant {instant:yyyy-MM-dd HH:mm:ss} deve ter exatamente 1 item ou gap");

            ChannelTimelineItemViewModel item = covering[0];
            Option<Playout> activePlayout = ChannelScheduleResolver.ResolveActivePlayout(loadedPlayouts, instant);

            if (item.IsGap)
            {
                item.Title.ShouldBe("Sem fallback: o canal mostrará a tela de erro");
                item.PlayoutId.ShouldBeNull();
            }
            else
            {
                activePlayout.IsSome.ShouldBeTrue($"No instante {instant:yyyy-MM-dd HH:mm:ss}, streaming resolver deveria encontrar playout ativo");
                int expectedPlayoutId = activePlayout.Match(p => p.Id, () => 0);
                item.PlayoutId.ShouldBe(expectedPlayoutId, $"No instante {instant:yyyy-MM-dd HH:mm:ss}, playout da timeline deve ser igual ao do streaming resolver");
                item.Title.ShouldNotBeNullOrWhiteSpace();
            }

            compared++;
        }

        compared.ShouldBe(50);
    }

    [Test]
    public async Task ChannelTimeline_Integration_Pagination_Should_Work_Correctly()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var from = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddHours(10);
        int channelId = _testChannel.Id;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 1,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual
            };
            await db.Playouts.AddAsync(p1, cts.Token);

            for (int h = 0; h < 10; h++)
            {
                DateTimeOffset itemStart = from.AddHours(h);
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = 1,
                    MediaItemId = _movie1.Id,
                    Start = itemStart.UtcDateTime,
                    Finish = itemStart.AddHours(1).UtcDateTime,
                    CustomTitle = $"Item_{h}",
                    FillerKind = FillerKind.None
                });
            }

            await db.SaveChangesAsync(cts.Token);
        }

        // Página 1 com 3 itens
        var page1 = await _handler.Handle(new GetChannelTimeline(channelId, from, to, PageNumber: 1, PageSize: 3), cts.Token);
        page1.TotalCount.ShouldBe(10);
        page1.Items.Count.ShouldBe(3);
        page1.PageNumber.ShouldBe(1);
        page1.Items[0].CustomTitle.ShouldBe("Item_0");
        page1.Items[2].CustomTitle.ShouldBe("Item_2");

        // Página 2 com 3 itens
        var page2 = await _handler.Handle(new GetChannelTimeline(channelId, from, to, PageNumber: 2, PageSize: 3), cts.Token);
        page2.TotalCount.ShouldBe(10);
        page2.Items.Count.ShouldBe(3);
        page2.PageNumber.ShouldBe(2);
        page2.Items[0].CustomTitle.ShouldBe("Item_3");

        // Página 4 (última página com 1 item)
        var page4 = await _handler.Handle(new GetChannelTimeline(channelId, from, to, PageNumber: 4, PageSize: 3), cts.Token);
        page4.TotalCount.ShouldBe(10);
        page4.Items.Count.ShouldBe(1);
        page4.PageNumber.ShouldBe(4);
        page4.Items[0].CustomTitle.ShouldBe("Item_9");
    }

    [Test]
    public async Task ChannelTimeline_Integration_Mutation_Naive_Union_Fails_Consistency()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var from = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(1);
        int channelId = _testChannel.Id;
        int p1Id;
        int p3Id;

        await using (TvContext db = _contextFactory.CreateDbContext())
        {
            var p1 = new Playout
            {
                Id = 1,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.SempreAtivo,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual
            };

            var p3 = new Playout
            {
                Id = 3,
                ChannelId = channelId,
                IsEnabled = true,
                CalendarMode = PlayoutCalendarMode.DatasEspecificas,
                DeliveryMode = PlayoutDeliveryMode.Loop,
                WindowEndBehavior = PlayoutWindowEndBehavior.TerminarItemAtual,
                CalendarRules = new List<PlayoutCalendarRule>
                {
                    new()
                    {
                        StartDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc),
                        EndDate = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc)
                    }
                }
            };

            await db.Playouts.AddRangeAsync(p1, p3);
            await db.SaveChangesAsync(cts.Token);

            p1Id = p1.Id;
            p3Id = p3.Id;

            for (int h = 0; h < 24; h++)
            {
                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p1Id,
                    MediaItemId = _movie1.Id,
                    Start = from.AddHours(h).UtcDateTime,
                    Finish = from.AddHours(h + 1).UtcDateTime,
                    CustomTitle = $"P1_Item_{h}"
                });

                db.PlayoutItems.Add(new PlayoutItem
                {
                    PlayoutId = p3Id,
                    MediaItemId = _movie3.Id,
                    Start = from.AddHours(h).UtcDateTime,
                    Finish = from.AddHours(h + 1).UtcDateTime,
                    CustomTitle = $"P3_Item_{h}"
                });
            }

            await db.SaveChangesAsync(cts.Token);
        }

        // 1. Resolvedor real: P3 vence e não há sobreposição
        var realResult = await _handler.Handle(new GetChannelTimeline(channelId, from, to, PageNumber: 1, PageSize: 100), cts.Token);
        realResult.TotalCount.ShouldBe(24);
        realResult.Items.All(it => it.PlayoutId == p3Id).ShouldBeTrue();

        // 2. Mutação ingênua (UseNaiveUnion = true):
        var naiveResult = await _handler.Handle(new GetChannelTimeline(channelId, from, to, PageNumber: 1, PageSize: 100, UseNaiveUnion: true), cts.Token);

        // Prova de mutação (D14): União ingênua tem 48 itens (24 de P1 + 24 de P3) gerando sobreposição em todos os instantes
        naiveResult.TotalCount.ShouldBe(48);

        var instant = from.AddHours(5).AddMinutes(30);
        var naiveCovering = naiveResult.Items.Where(it => it.Start <= instant && it.Finish > instant).ToList();
        naiveCovering.Count.ShouldBe(2, "União ingênua deve ter 2 itens sobrepostos no mesmo instante");

        // O streaming escolheria P3, mas a união ingênua tem P1 e P3 colidindo
        naiveCovering.Any(it => it.PlayoutId == p1Id).ShouldBeTrue();
        naiveCovering.Any(it => it.PlayoutId == p3Id).ShouldBeTrue();
    }

    private sealed class TestDbContextFactory : IDbContextFactory<TvContext>
    {
        private readonly DbContextOptions<TvContext> _options;

        public TestDbContextFactory(DbContextOptions<TvContext> options) => _options = options;

        public TvContext CreateDbContext() =>
            new(_options, NullLoggerFactory.Instance, new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));

        public Task<TvContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
