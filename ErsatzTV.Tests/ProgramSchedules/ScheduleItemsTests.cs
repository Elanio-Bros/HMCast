using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application;
using ErsatzTV.Application.ProgramSchedules;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.ProgramSchedules;

[TestFixture]
public class ScheduleItemsTests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ProgramScheduleRepository _programScheduleRepository;
    private System.Threading.Channels.Channel<IBackgroundServiceRequest> _channel;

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
        _programScheduleRepository = new ProgramScheduleRepository(_contextFactory);

        await using TvContext dbContext = _contextFactory.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        _channel = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task ReplaceProgramScheduleItems_Should_Persist_All_Fields_And_Reload_Intact()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var schedule = new ProgramSchedule { Name = "Grade Teste Completa" };
            var collection = new Collection { Name = "Coleção Filmes Clássicos" };
            var layout = new ScreenLayout { Name = "Layout Faixa Noturna", AspectRatio = "16:9" };

            await dbContext.ProgramSchedules.AddAsync(schedule);
            await dbContext.Collections.AddAsync(collection);
            await dbContext.ScreenLayouts.AddAsync(layout);
            await dbContext.SaveChangesAsync();

            var handler = new ReplaceProgramScheduleItemsHandler(_programScheduleRepository, _channel.Writer);

            var item = new ReplaceProgramScheduleItem(
                Index: 0,
                StartType: StartType.Fixed,
                StartTime: new TimeSpan(14, 30, 0),
                FixedStartTimeBehavior: FixedStartTimeBehavior.Strict,
                PlayoutMode: PlayoutMode.Duration,
                CollectionType: CollectionType.Collection,
                CollectionId: collection.Id,
                SmartCollectionId: null,
                MediaItemId: null,
                PlaylistId: null,
                SearchTitle: null,
                SearchQuery: null,
                PlaybackOrder: PlaybackOrder.Shuffle,
                MarathonGroupBy: MarathonGroupBy.None,
                MarathonShuffleGroups: false,
                MarathonShuffleItems: false,
                FillWithGroupMode: FillWithGroupMode.None,
                MultipleCount: null,
                Count: 5,
                IsRerun: true,
                RerunWindowDays: 14,
                CustomTitle: "Faixa Personalizada",
                GuideMode: GuideMode.Normal,
                PreferredAudioLanguageCode: "por",
                PreferredAudioTitle: null,
                PreferredSubtitleLanguageCode: "por",
                SubtitleMode: null,
                DurationMode: ScheduleItemDurationMode.FixedTimeBlock,
                TargetDuration: TimeSpan.FromHours(2),
                RespectMediaSkipChapters: true,
                FillCommercialGapsWithFillers: true,
                ScreenLayoutId: layout.Id
            );

            var result = await handler.Handle(
                new ReplaceProgramScheduleItems(schedule.Id, new List<ReplaceProgramScheduleItem> { item }),
                CancellationToken.None);

            result.IsRight.ShouldBeTrue();
            result.IfRight(items =>
            {
                var list = items.ToList();
                list.Count.ShouldBe(1);
                ProgramScheduleItemViewModel vm = list[0];
                vm.StartType.ShouldBe(StartType.Fixed);
                vm.StartTime.ShouldBe(new TimeSpan(14, 30, 0));
                vm.FixedStartTimeBehavior.ShouldBe(FixedStartTimeBehavior.Strict);
                vm.DurationMode.ShouldBe(ScheduleItemDurationMode.FixedTimeBlock);
                vm.TargetDuration.ShouldBe(TimeSpan.FromHours(2));
                vm.CollectionType.ShouldBe(CollectionType.Collection);
                vm.Count.ShouldBe(5);
                vm.PlaybackOrder.ShouldBe(PlaybackOrder.Shuffle);
                vm.RespectMediaSkipChapters.ShouldBeTrue();
                vm.FillCommercialGapsWithFillers.ShouldBeTrue();
                vm.IsRerun.ShouldBeTrue();
                vm.RerunWindowDays.ShouldBe(14);
                vm.ScreenLayoutId.ShouldBe(layout.Id);
            });
        }

        // Recarrega do banco via GetProgramScheduleItemsHandler e valida que todos os campos foram mantidos intactos
        var getHandler = new GetProgramScheduleItemsHandler(_programScheduleRepository);
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var schedule = await dbContext.ProgramSchedules.FirstAsync();
            var reloaded = await getHandler.Handle(new GetProgramScheduleItems(schedule.Id), CancellationToken.None);

            reloaded.Count.ShouldBe(1);
            ProgramScheduleItemViewModel item = reloaded[0];
            item.Index.ShouldBe(0);
            item.StartType.ShouldBe(StartType.Fixed);
            item.StartTime.ShouldBe(new TimeSpan(14, 30, 0));
            item.FixedStartTimeBehavior.ShouldBe(FixedStartTimeBehavior.Strict);
            item.DurationMode.ShouldBe(ScheduleItemDurationMode.FixedTimeBlock);
            item.TargetDuration.ShouldBe(TimeSpan.FromHours(2));
            item.CollectionType.ShouldBe(CollectionType.Collection);
            item.Collection.ShouldNotBeNull();
            item.Collection.Name.ShouldBe("Coleção Filmes Clássicos");
            item.Count.ShouldBe(5);
            item.PlaybackOrder.ShouldBe(PlaybackOrder.Shuffle);
            item.RespectMediaSkipChapters.ShouldBeTrue();
            item.FillCommercialGapsWithFillers.ShouldBeTrue();
            item.IsRerun.ShouldBeTrue();
            item.RerunWindowDays.ShouldBe(14);
            item.ScreenLayoutId.ShouldNotBeNull();
            item.ScreenLayoutId.Value.ShouldBeGreaterThan(0);
            item.ScreenLayoutName.ShouldBe("Layout Faixa Noturna");
        }
    }

    [Test]
    public async Task ReplaceProgramScheduleItems_Should_Support_Dynamic_And_ContentDriven()
    {
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var schedule = new ProgramSchedule { Name = "Grade Dinamica" };
            var playlist = new Playlist { Name = "Playlist Geral" };

            await dbContext.ProgramSchedules.AddAsync(schedule);
            await dbContext.Playlists.AddAsync(playlist);
            await dbContext.SaveChangesAsync();

            var handler = new ReplaceProgramScheduleItemsHandler(_programScheduleRepository, _channel.Writer);

            var item = new ReplaceProgramScheduleItem(
                Index: 0,
                StartType: StartType.Dynamic,
                StartTime: null,
                FixedStartTimeBehavior: null,
                PlayoutMode: PlayoutMode.Flood,
                CollectionType: CollectionType.Playlist,
                CollectionId: null,
                SmartCollectionId: null,
                MediaItemId: null,
                PlaylistId: playlist.Id,
                SearchTitle: null,
                SearchQuery: null,
                PlaybackOrder: PlaybackOrder.None,
                MarathonGroupBy: MarathonGroupBy.None,
                MarathonShuffleGroups: false,
                MarathonShuffleItems: false,
                FillWithGroupMode: FillWithGroupMode.None,
                MultipleCount: null,
                Count: null,
                IsRerun: false,
                RerunWindowDays: null,
                CustomTitle: null,
                GuideMode: GuideMode.Normal,
                PreferredAudioLanguageCode: null,
                PreferredAudioTitle: null,
                PreferredSubtitleLanguageCode: null,
                SubtitleMode: null,
                DurationMode: ScheduleItemDurationMode.ContentDriven,
                TargetDuration: null,
                RespectMediaSkipChapters: false,
                FillCommercialGapsWithFillers: false,
                ScreenLayoutId: null
            );

            var result = await handler.Handle(
                new ReplaceProgramScheduleItems(schedule.Id, new List<ReplaceProgramScheduleItem> { item }),
                CancellationToken.None);

            result.IsRight.ShouldBeTrue();
        }

        var getHandler = new GetProgramScheduleItemsHandler(_programScheduleRepository);
        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var schedule = await dbContext.ProgramSchedules.FirstAsync();
            var reloaded = await getHandler.Handle(new GetProgramScheduleItems(schedule.Id), CancellationToken.None);

            reloaded.Count.ShouldBe(1);
            ProgramScheduleItemViewModel item = reloaded[0];
            item.StartType.ShouldBe(StartType.Dynamic);
            item.StartTime.ShouldBeNull();
            item.FixedStartTimeBehavior.ShouldBeNull();
            item.DurationMode.ShouldBe(ScheduleItemDurationMode.ContentDriven);
            item.TargetDuration.ShouldBeNull();
            item.CollectionType.ShouldBe(CollectionType.Playlist);
            item.Playlist.ShouldNotBeNull();
            item.Playlist.Name.ShouldBe("Playlist Geral");
            item.Count.ShouldBeNull();
            item.RespectMediaSkipChapters.ShouldBeFalse();
            item.FillCommercialGapsWithFillers.ShouldBeFalse();
            item.IsRerun.ShouldBeFalse();
            item.ScreenLayoutId.ShouldBeNull();
            item.ScreenLayoutName.ShouldBeNull();
        }
    }

    [Test]
    public async Task ReplaceProgramScheduleItems_Should_Persist_Commercials_And_Reload_Intact()
    {
        int scheduleId;
        int preset1Id;
        int preset2Id;

        await using (TvContext dbContext = _contextFactory.CreateDbContext())
        {
            var schedule = new ProgramSchedule { Name = "Grade com Comerciais" };
            var collection = new Collection { Name = "Coleção de Desenhos" };
            var preset1 = new CommercialPreset { Name = "Comercial de Abertura", Kind = CommercialKind.Preroll };
            var preset2 = new CommercialPreset { Name = "Comercial de Intervalo", Kind = CommercialKind.Midroll };

            await dbContext.ProgramSchedules.AddAsync(schedule);
            await dbContext.Collections.AddAsync(collection);
            await dbContext.CommercialPresets.AddRangeAsync(preset1, preset2);
            await dbContext.SaveChangesAsync();

            scheduleId = schedule.Id;
            preset1Id = preset1.Id;
            preset2Id = preset2.Id;

            var handler = new ReplaceProgramScheduleItemsHandler(_programScheduleRepository, _channel.Writer);

            var commercials = new List<ReplaceProgramScheduleItemCommercial>
            {
                new(preset1Id, CommercialBreakPlacement.BeforeItem),
                new(preset2Id, CommercialBreakPlacement.MidrollChapters)
            };

            var item = new ReplaceProgramScheduleItem(
                Index: 0,
                StartType: StartType.Dynamic,
                StartTime: null,
                FixedStartTimeBehavior: null,
                PlayoutMode: PlayoutMode.One,
                CollectionType: CollectionType.Collection,
                CollectionId: collection.Id,
                SmartCollectionId: null,
                MediaItemId: null,
                PlaylistId: null,
                SearchTitle: null,
                SearchQuery: null,
                PlaybackOrder: PlaybackOrder.Shuffle,
                MarathonGroupBy: MarathonGroupBy.None,
                MarathonShuffleGroups: false,
                MarathonShuffleItems: false,
                FillWithGroupMode: FillWithGroupMode.None,
                MultipleCount: null,
                Count: 1,
                IsRerun: false,
                RerunWindowDays: null,
                CustomTitle: null,
                GuideMode: GuideMode.Normal,
                PreferredAudioLanguageCode: null,
                PreferredAudioTitle: null,
                PreferredSubtitleLanguageCode: null,
                SubtitleMode: null,
                DurationMode: ScheduleItemDurationMode.ContentDriven,
                TargetDuration: null,
                RespectMediaSkipChapters: true,
                FillCommercialGapsWithFillers: true,
                ScreenLayoutId: null,
                Commercials: commercials
            );

            var result = await handler.Handle(
                new ReplaceProgramScheduleItems(schedule.Id, new List<ReplaceProgramScheduleItem> { item }),
                CancellationToken.None);

            result.IsRight.ShouldBeTrue();
            result.IfRight(items =>
            {
                var list = items.ToList();
                list.Count.ShouldBe(1);
                var vm = list[0];
                vm.Commercials.Count.ShouldBe(2);
                vm.Commercials[0].CommercialPresetId.ShouldBe(preset1Id);
                vm.Commercials[0].CommercialPresetName.ShouldBe("Comercial de Abertura");
                vm.Commercials[0].Placement.ShouldBe(CommercialBreakPlacement.BeforeItem);
                vm.Commercials[1].CommercialPresetId.ShouldBe(preset2Id);
                vm.Commercials[1].CommercialPresetName.ShouldBe("Comercial de Intervalo");
                vm.Commercials[1].Placement.ShouldBe(CommercialBreakPlacement.MidrollChapters);
            });
        }

        var getHandler = new GetProgramScheduleItemsHandler(_programScheduleRepository);
        var reloaded = await getHandler.Handle(new GetProgramScheduleItems(scheduleId), CancellationToken.None);

        reloaded.Count.ShouldBe(1);
        var reloadedItem = reloaded[0];
        reloadedItem.Commercials.Count.ShouldBe(2);
        reloadedItem.Commercials[0].CommercialPresetId.ShouldBe(preset1Id);
        reloadedItem.Commercials[0].CommercialPresetName.ShouldBe("Comercial de Abertura");
        reloadedItem.Commercials[0].Placement.ShouldBe(CommercialBreakPlacement.BeforeItem);
        reloadedItem.Commercials[1].CommercialPresetId.ShouldBe(preset2Id);
        reloadedItem.Commercials[1].CommercialPresetName.ShouldBe("Comercial de Intervalo");
        reloadedItem.Commercials[1].Placement.ShouldBe(CommercialBreakPlacement.MidrollChapters);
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
