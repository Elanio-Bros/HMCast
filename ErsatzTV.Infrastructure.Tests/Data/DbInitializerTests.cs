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

        // Rádio Web (áudio puro)
        var radio = profiles.FirstOrDefault(p => p.Name == "Rádio Web");
        radio.ShouldNotBeNull();
        radio.VideoFormat.ShouldBe(FFmpegProfileVideoFormat.None);
        radio.VideoBitrate.ShouldBe(0);
        radio.VideoBufferSize.ShouldBe(0);
        radio.NormalizeVideo.ShouldBeFalse();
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
        ch.StreamingEngine.ShouldBe(StreamingEngine.Next);
        ch.StreamingMode.ShouldBe(StreamingMode.TransportStreamHybrid);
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
}
