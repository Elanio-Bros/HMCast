using System.Data.Common;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Api.Channels;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using ErsatzTV.Infrastructure;
using ErsatzTV.Infrastructure.Data;
using ErsatzTV.Infrastructure.Data.Repositories;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shouldly;
using DomainChannel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Tests.Channels;

[TestFixture]
public class ChannelT1221Tests
{
    private DbConnection _connection;
    private DbContextOptions<TvContext> _contextOptions;
    private TestDbContextFactory _contextFactory;
    private ChannelWriter<IBackgroundServiceRequest> _channelWriter;
    private ISearchTargets _searchTargets;
    private int _ffmpegProfileId;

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

        var profile = new FFmpegProfile
        {
            Name = "1080p FHD",
            Resolution = new Resolution { Name = "1920x1080", Height = 1080, Width = 1920 },
            NormalizeVideo = true,
            VideoFormat = FFmpegProfileVideoFormat.H264
        };
        await dbContext.FFmpegProfiles.AddAsync(profile);
        await dbContext.SaveChangesAsync();
        _ffmpegProfileId = profile.Id;

        _channelWriter = System.Threading.Channels.Channel.CreateUnbounded<IBackgroundServiceRequest>().Writer;
        _searchTargets = Substitute.For<ISearchTargets>();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_connection != null)
        {
            await _connection.DisposeAsync();
        }
    }

    [Test]
    public async Task CreateChannel_And_UpdateChannel_Without_StreamingEngine_Or_StreamingMode_Succeeds()
    {
        var createHandler = new CreateChannelHandler(_channelWriter, new ChannelRepository(_contextFactory), new FFmpegProfileRepository(_contextFactory), _searchTargets);

        var createCmd = new CreateChannel(
            Name: "Canal Teste T12.21",
            Number: "99",
            Group: "HMCast",
            Categories: "Test",
            FFmpegProfileId: _ffmpegProfileId,
            SlugSeconds: null,
            Logo: null,
            StreamSelectorMode: ChannelStreamSelectorMode.Default,
            StreamSelector: string.Empty,
            PreferredAudioLanguageCode: "por",
            PreferredAudioTitle: string.Empty,
            PlayoutSource: ChannelPlayoutSource.Generated,
            PlayoutMode: ChannelPlayoutMode.Continuous,
            MirrorSourceChannelId: null,
            PlayoutOffset: null,
            NextEngineTextSubtitleMode: NextEngineTextSubtitleMode.Burn,
            PreferredSubtitleLanguageCode: string.Empty,
            SubtitleMode: ChannelSubtitleMode.None,
            IdleBehavior: ChannelIdleBehavior.PreCache,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television);

        Either<BaseError, CreateChannelResult> createResult = await createHandler.Handle(createCmd, CancellationToken.None);
        createResult.IsRight.ShouldBeTrue();
        int createdId = 0;
        createResult.Match(
            r => createdId = r.ChannelId,
            _ => Assert.Fail("Falha ao criar canal"));

        createdId.ShouldBeGreaterThan(0);

        await using (TvContext db = await _contextFactory.CreateDbContextAsync())
        {
            DomainChannel c = await db.Channels.FindAsync(createdId);
            c.ShouldNotBeNull();
            c.Number.ShouldBe("99");
            c.Name.ShouldBe("Canal Teste T12.21");
            c.IdleBehavior.ShouldBe(ChannelIdleBehavior.PreCache);
        }

        var updateHandler = new UpdateChannelHandler(_channelWriter, new ChannelRepository(_contextFactory), new PlayoutRepository(_contextFactory), _searchTargets);
        var updateCmd = new UpdateChannel(
            ChannelId: createdId,
            Name: "Canal Teste T12.21 Atualizado",
            Number: "99",
            Group: "HMCast",
            Categories: "Test,Atualizado",
            FFmpegProfileId: _ffmpegProfileId,
            SlugSeconds: null,
            Logo: null,
            StreamSelectorMode: ChannelStreamSelectorMode.Default,
            StreamSelector: string.Empty,
            PreferredAudioLanguageCode: "por",
            PreferredAudioTitle: string.Empty,
            PlayoutSource: ChannelPlayoutSource.Generated,
            PlayoutMode: ChannelPlayoutMode.Continuous,
            MirrorSourceChannelId: null,
            PlayoutOffset: null,
            NextEngineTextSubtitleMode: NextEngineTextSubtitleMode.Burn,
            PreferredSubtitleLanguageCode: string.Empty,
            SubtitleMode: ChannelSubtitleMode.None,
            IdleBehavior: ChannelIdleBehavior.PreCache,
            IsEnabled: true,
            ShowInEpg: true,
            Mode: ChannelMode.Television);

        Either<BaseError, ChannelViewModel> updateResult = await updateHandler.Handle(updateCmd, CancellationToken.None);
        updateResult.IsRight.ShouldBeTrue();

        await using (TvContext db = await _contextFactory.CreateDbContextAsync())
        {
            DomainChannel c = await db.Channels.FindAsync(createdId);
            c.ShouldNotBeNull();
            c.Name.ShouldBe("Canal Teste T12.21 Atualizado");
            c.Categories.ShouldBe("Test,Atualizado");
        }
    }

    [Test]
    public async Task ChannelResponseModel_StreamingMode_Must_Be_HlsSegmenter_For_Api_Retrocompat()
    {
        // Regra D-A8: A propriedade string StreamingMode em ChannelResponseModel projeta o valor fixo "HLS Segmenter"
        // exclusivamente para manter retrocompatibilidade com clientes HTTP externos do endpoint GET /api/channels.
        var channel = new DomainChannel(Guid.NewGuid())
        {
            Id = 1,
            Number = "1",
            Name = "HMCast Test",
            FFmpegProfile = new FFmpegProfile { Name = "1080p FHD" },
            PreferredAudioLanguageCode = "por"
        };

        ChannelResponseModel responseModel = Mapper.ProjectToResponseModel(channel);
        responseModel.StreamingMode.ShouldBe("HLS Segmenter");

        // Validar também via Handler da API
        await using (TvContext db = await _contextFactory.CreateDbContextAsync())
        {
            channel.FFmpegProfileId = _ffmpegProfileId;
            channel.FFmpegProfile = null;
            await db.Channels.AddAsync(channel);
            await db.SaveChangesAsync();
        }

        IChannelRepository repo = new ChannelRepository(_contextFactory);
        var apiHandler = new GetAllChannelsForApiHandler(repo);

        List<ChannelResponseModel> result = await apiHandler.Handle(new GetAllChannelsForApi(), CancellationToken.None);
        result.Count.ShouldBeGreaterThan(0);
        ChannelResponseModel item = result.First(c => c.Number == "1");
        item.StreamingMode.ShouldBe("HLS Segmenter");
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
