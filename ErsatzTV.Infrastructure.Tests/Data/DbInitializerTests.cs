using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Infrastructure.Tests.Data;

[TestFixture]
public class DbInitializerTests
{
    private string _tempDbPath = null!;
    private ServiceProvider _serviceProvider = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"hmcast_dbinit_test_{Guid.NewGuid():N}.sqlite3");

        TvContext.IsSqlite = true;
        TvContext.LastInsertedRowId = "last_insert_rowid()";
        TvContext.CaseInsensitiveCollation = "NOCASE";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));
        services.AddDbContext<TvContext>(options =>
            options.UseSqlite(
                $"Data Source={_tempDbPath};foreign keys=true;",
                o => o.MigrationsAssembly("ErsatzTV.Infrastructure.Sqlite")));

        _serviceProvider = services.BuildServiceProvider();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _serviceProvider.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_tempDbPath))
            {
                File.Delete(_tempDbPath);
            }
        }
        catch
        {
            // ignorar lock eventual do OS
        }
    }

    private TvContext CreateContext()
    {
        var scope = _serviceProvider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<TvContext>();
    }

    [Test]
    public async Task DbInitializer_OnNewDatabase_ShouldSeedExactly4ProfilesAndHMCastChannel()
    {
        await using TvContext context = CreateContext();
        await context.Database.MigrateAsync();

        await DbInitializer.Initialize(context, CancellationToken.None);

        var profiles = await context.FFmpegProfiles
            .Include(p => p.Resolution)
            .OrderBy(p => p.Id)
            .ToListAsync();

        profiles.Count.ShouldBe(4);

        // 1080p FHD
        var fhd = profiles.FirstOrDefault(p => p.Name == "1080p FHD");
        fhd.ShouldNotBeNull();
        fhd.VideoBitrate.ShouldBe(6000);
        fhd.VideoBufferSize.ShouldBe(12000);
        fhd.AudioBitrate.ShouldBe(192);
        fhd.AudioBufferSize.ShouldBe(384);
        fhd.Resolution.Width.ShouldBe(1920);
        fhd.Resolution.Height.ShouldBe(1080);
        fhd.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        fhd.AudioFormat.ShouldBe(FFmpegProfileAudioFormat.Aac);

        // 720p HD
        var hd = profiles.FirstOrDefault(p => p.Name == "720p HD");
        hd.ShouldNotBeNull();
        hd.VideoBitrate.ShouldBe(3500);
        hd.VideoBufferSize.ShouldBe(7000);
        hd.AudioBitrate.ShouldBe(160);
        hd.AudioBufferSize.ShouldBe(320);
        hd.Resolution.Width.ShouldBe(1280);
        hd.Resolution.Height.ShouldBe(720);
        hd.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        hd.AudioFormat.ShouldBe(FFmpegProfileAudioFormat.Aac);

        // 480p SD
        var sd = profiles.FirstOrDefault(p => p.Name == "480p SD");
        sd.ShouldNotBeNull();
        sd.VideoBitrate.ShouldBe(1500);
        sd.VideoBufferSize.ShouldBe(3000);
        sd.AudioBitrate.ShouldBe(128);
        sd.AudioBufferSize.ShouldBe(256);
        (sd.Resolution.Height == 480).ShouldBeTrue();
        sd.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        sd.AudioFormat.ShouldBe(FFmpegProfileAudioFormat.Aac);

        // Rádio Web (vídeo sintético de baixo custo para compatibilidade com Next - T12.20)
        var radio = profiles.FirstOrDefault(p => p.Name == "Rádio Web");
        radio.ShouldNotBeNull();
        radio.Resolution.Width.ShouldBe(320);
        radio.Resolution.Height.ShouldBe(180);
        radio.FrameRate.ShouldBe("10");
        radio.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        radio.VideoBitrate.ShouldBe(64);
        radio.VideoBufferSize.ShouldBe(128);
        radio.NormalizeVideo.ShouldBeTrue();
        radio.AudioBitrate.ShouldBe(192);
        radio.AudioBufferSize.ShouldBe(384);
        radio.AudioFormat.ShouldBe(FFmpegProfileAudioFormat.Aac);

        // Canal padrão HMCast
        var channels = await context.Channels.Include(c => c.FFmpegProfile).ToListAsync();
        channels.Count.ShouldBe(1);
        var ch = channels[0];
        ch.Name.ShouldBe("HMCast");
        ch.Number.ShouldBe("1");
        ch.Mode.ShouldBe(ChannelMode.Television);
        ch.FFmpegProfile.Name.ShouldBe("1080p FHD");
        ch.IsEnabled.ShouldBeTrue();
    }

    [Test]
    public async Task DbInitializer_RunningTwice_ShouldNotDuplicateAnyProfilesOrChannels()
    {
        await using TvContext context = CreateContext();
        await context.Database.MigrateAsync();

        // 1ª execução
        await DbInitializer.Initialize(context, CancellationToken.None);

        int profilesCountFirst = await context.FFmpegProfiles.CountAsync();
        int channelsCountFirst = await context.Channels.CountAsync();
        int resolutionsCountFirst = await context.Resolutions.CountAsync();

        profilesCountFirst.ShouldBe(4);
        channelsCountFirst.ShouldBe(1);

        // 2ª execução
        await DbInitializer.Initialize(context, CancellationToken.None);

        int profilesCountSecond = await context.FFmpegProfiles.CountAsync();
        int channelsCountSecond = await context.Channels.CountAsync();
        int resolutionsCountSecond = await context.Resolutions.CountAsync();

        profilesCountSecond.ShouldBe(profilesCountFirst);
        channelsCountSecond.ShouldBe(channelsCountFirst);
        resolutionsCountSecond.ShouldBe(resolutionsCountFirst);
    }

    [Test]
    public async Task DbInitializer_When1080pResolutionAlreadyExists_ShouldInsertMissingProfilesWithoutAborting()
    {
        await using TvContext context = CreateContext();
        await context.Database.MigrateAsync();

        // Simula banco com resolução 1920x1080 já presente antes de chamar DbInitializer
        var preExistingRes = new Resolution { Name = "1920x1080", Width = 1920, Height = 1080 };
        await context.Resolutions.AddAsync(preExistingRes);
        await context.SaveChangesAsync();

        // Chama o DbInitializer
        await DbInitializer.Initialize(context, CancellationToken.None);

        // Não pode ter abortado prematuramente: deve conter todos os 4 perfis e o canal HMCast
        var profileNames = await context.FFmpegProfiles.Select(p => p.Name).ToListAsync();
        profileNames.Count.ShouldBe(4);
        profileNames.ShouldContain("1080p FHD");
        profileNames.ShouldContain("720p HD");
        profileNames.ShouldContain("480p SD");
        profileNames.ShouldContain("Rádio Web");

        var channel = await context.Channels.FirstOrDefaultAsync(c => c.Name == "HMCast");
        channel.ShouldNotBeNull();
    }

    [Test]
    public async Task DbInitializer_RadioWebProfile_D14_MutationProof_ShouldEnforceLowCostBudget()
    {
        // D14 Mutation Proof:
        // O perfil de Rádio no Next exige vídeo sintético (lavfi), mas DEVE ter consumo mínimo de recursos.
        // Orçamento máximo de baixo custo: Resolução <= 320x180, FPS <= 10, Bitrate <= 100 kbps.
        await using TvContext context = CreateContext();
        await context.Database.MigrateAsync();
        await DbInitializer.Initialize(context, CancellationToken.None);

        var radio = await context.FFmpegProfiles
            .Include(p => p.Resolution)
            .FirstOrDefaultAsync(p => p.Name == "Rádio Web");

        radio.ShouldNotBeNull();
        radio.Resolution.Width.ShouldBeLessThanOrEqualTo(320);
        radio.Resolution.Height.ShouldBeLessThanOrEqualTo(180);
        int.TryParse(radio.FrameRate, out int fps).ShouldBeTrue();
        fps.ShouldBeLessThanOrEqualTo(10);
        radio.VideoBitrate.ShouldBeLessThanOrEqualTo(100);
        radio.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        radio.NormalizeVideo.ShouldBeTrue();
    }

    [Test]
    public async Task DbInitializer_WhenPreExistingLegacyRadioProfile_ShouldUpgradeToLowCostNextProfile()
    {
        await using TvContext context = CreateContext();
        await context.Database.MigrateAsync();

        // 1. Simula banco legado com perfil "Rádio Web" antigo (sem vídeo / 0 bitrate / 640x360)
        var res360 = new Resolution { Name = "640x360", Width = 640, Height = 360 };
        await context.Resolutions.AddAsync(res360);
        await context.SaveChangesAsync();

        var legacyRadio = FFmpegProfile.New("Rádio Web", res360);
        legacyRadio.VideoFormat = FFmpegProfileVideoFormat.None;
        legacyRadio.VideoBitrate = 0;
        legacyRadio.VideoBufferSize = 0;
        legacyRadio.NormalizeVideo = false;
        legacyRadio.FrameRate = null;
        await context.FFmpegProfiles.AddAsync(legacyRadio);
        await context.SaveChangesAsync();

        // 2. Executa DbInitializer (atualização idempotente)
        await DbInitializer.Initialize(context, CancellationToken.None);

        // 3. Verifica que foi atualizado para os parâmetros mínimos da T12.20
        var updatedRadio = await context.FFmpegProfiles
            .Include(p => p.Resolution)
            .FirstOrDefaultAsync(p => p.Name == "Rádio Web");

        updatedRadio.ShouldNotBeNull();
        updatedRadio.Resolution.Width.ShouldBe(320);
        updatedRadio.Resolution.Height.ShouldBe(180);
        updatedRadio.FrameRate.ShouldBe("10");
        updatedRadio.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.H264);
        updatedRadio.VideoBitrate.ShouldBe(64);
        updatedRadio.VideoBufferSize.ShouldBe(128);
        updatedRadio.NormalizeVideo.ShouldBeTrue();
    }
}
