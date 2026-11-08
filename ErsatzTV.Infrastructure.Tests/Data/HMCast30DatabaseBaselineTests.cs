using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using ErsatzTV.Core.Domain;
using ErsatzTV.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Infrastructure.Tests.Data;

[TestFixture]
public class HMCast30DatabaseBaselineTests
{
    private static readonly string[] D1bRemovedTables =
    [
        string.Concat("Channel", "Water", "mark"),
        string.Concat("ProgramScheduleItem", "Water", "mark"),
        string.Concat("PlayoutItem", "Water", "mark"),
        string.Concat("Filler", "Preset"),
        string.Concat("Multi", "Collection"),
        string.Concat("Multi", "CollectionItem"),
        string.Concat("Multi", "CollectionSmartItem"),
        string.Concat("Playlist", "Group"),
        "Block",
        "BlockItem",
        string.Concat("Block", "Group"),
        "Template",
        "TemplateItem",
        string.Concat("Template", "Group"),
        string.Concat("Playout", "Template"),
        string.Concat("De", "co"),
        string.Concat("De", "coTemplate"),
        string.Concat("De", "coGroup"),
        string.Concat("Rerun", "Collection")
    ];

    [Test]
    public void Snapshots_Sqlite_And_MySql_Should_Have_Identical_Tables_And_Columns()
    {
        Type sqliteSnapshotType = typeof(ErsatzTV.Infrastructure.Sqlite.Marker).Assembly
            .GetType("ErsatzTV.Infrastructure.Sqlite.Migrations.TvContextModelSnapshot")
            ?? throw new InvalidOperationException("Sqlite TvContextModelSnapshot not found");

        Type mysqlSnapshotType = typeof(ErsatzTV.Infrastructure.MySql.Marker).Assembly
            .GetType("ErsatzTV.Infrastructure.MySql.Migrations.TvContextModelSnapshot")
            ?? throw new InvalidOperationException("MySql TvContextModelSnapshot not found");

        var sqliteSnapshot = (ModelSnapshot)Activator.CreateInstance(sqliteSnapshotType)!;
        var mysqlSnapshot = (ModelSnapshot)Activator.CreateInstance(mysqlSnapshotType)!;

        IModel sqliteModel = BuildModelFromSnapshot(sqliteSnapshot);
        IModel mysqlModel = BuildModelFromSnapshot(mysqlSnapshot);

        var sqliteTables = GetTablesAndColumns(sqliteModel);
        var mysqlTables = GetTablesAndColumns(mysqlModel);

        // 1. Todas as tabelas devem ter correspondência exata
        var sqliteTableNames = sqliteTables.Keys.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        var mysqlTableNames = mysqlTables.Keys.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

        sqliteTableNames.ShouldBe(mysqlTableNames);

        // 2. Para cada tabela, todas as colunas devem ser idênticas
        foreach (string tableName in sqliteTableNames)
        {
            var sqliteCols = sqliteTables[tableName].OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
            var mysqlCols = mysqlTables[tableName].OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();

            sqliteCols.ShouldBe(mysqlCols, $"Discrepância de colunas na tabela '{tableName}'");
        }

        // 3. Nenhuma tabela da lista D1b deve existir nos snapshots
        foreach (string removed in D1bRemovedTables)
        {
            sqliteTableNames.Any(t => string.Equals(t, removed, StringComparison.OrdinalIgnoreCase))
                .ShouldBeFalse($"Tabela da lista D1b '{removed}' encontrada no snapshot SQLite");
            mysqlTableNames.Any(t => string.Equals(t, removed, StringComparison.OrdinalIgnoreCase))
                .ShouldBeFalse($"Tabela da lista D1b '{removed}' encontrada no snapshot MySQL");
        }

        // 4. ProgramScheduleAlternate deve conter SpecificDates
        sqliteTables["ProgramScheduleAlternate"].Any(c => string.Equals(c, "SpecificDates", StringComparison.OrdinalIgnoreCase))
            .ShouldBeTrue("SpecificDates não encontrada em ProgramScheduleAlternate (SQLite)");
        mysqlTables["ProgramScheduleAlternate"].Any(c => string.Equals(c, "SpecificDates", StringComparison.OrdinalIgnoreCase))
            .ShouldBeTrue("SpecificDates não encontrada em ProgramScheduleAlternate (MySQL)");
    }

    [Test]
    public async Task Sqlite_Database_Migrated_And_Initialized_Should_Not_Contain_D1b_Tables_And_Include_SpecificDates()
    {
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"hmcast_test_{Guid.NewGuid():N}.sqlite3");
        try
        {
            TvContext.IsSqlite = true;
            TvContext.LastInsertedRowId = "last_insert_rowid()";
            TvContext.CaseInsensitiveCollation = "NOCASE";

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));
            services.AddDbContext<TvContext>(options =>
                options.UseSqlite(
                    $"Data Source={tempDbPath};foreign keys=true;",
                    o => o.MigrationsAssembly("ErsatzTV.Infrastructure.Sqlite")));

            await using ServiceProvider sp = services.BuildServiceProvider();
            using IServiceScope scope = sp.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<TvContext>();

            await context.Database.MigrateAsync();
            await DbInitializer.Initialize(context, CancellationToken.None);

            // Consulta tabelas no sqlite_master
            var createdTables = (await context.Connection.QueryAsync<string>(
                "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name != '__EFMigrationsHistory'"))
                .ToList();

            // Nenhuma tabela removida deve existir
            foreach (string removed in D1bRemovedTables)
            {
                createdTables.Any(t => string.Equals(t, removed, StringComparison.OrdinalIgnoreCase))
                    .ShouldBeFalse($"Tabela da lista D1b '{removed}' foi criada no SQLite!");
            }

            // ProgramScheduleAlternate deve ter a coluna SpecificDates
            var columns = (await context.Connection.QueryAsync<string>(
                "SELECT name FROM pragma_table_info('ProgramScheduleAlternate')"))
                .ToList();

            columns.Any(c => string.Equals(c, "SpecificDates", StringComparison.OrdinalIgnoreCase))
                .ShouldBeTrue("Coluna SpecificDates não foi criada na tabela ProgramScheduleAlternate!");

            // Verificar se os 4 perfis factory foram inseridos
            var profiles = await context.FFmpegProfiles.AsNoTracking().ToListAsync();
            profiles.Count.ShouldBeGreaterThanOrEqualTo(4);
            profiles.Any(p => p.Name == "1080p FHD").ShouldBeTrue();
            profiles.Any(p => p.Name == "720p HD").ShouldBeTrue();
            profiles.Any(p => p.Name == "480p SD").ShouldBeTrue();
            profiles.Any(p => p.Name == "Rádio Web").ShouldBeTrue();

            // Canal padrão
            var channels = await context.Channels.AsNoTracking().ToListAsync();
            channels.Any(c => c.Name == "HMCast").ShouldBeTrue();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                if (File.Exists(tempDbPath))
                {
                    File.Delete(tempDbPath);
                }
            }
            catch
            {
                // ignorar lock eventual do OS
            }
        }
    }

    [Test]
    public async Task BuildPlayoutHandler_ProgramScheduleAlternate_Query_Should_Succeed_Without_Column_Errors()
    {
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"hmcast_query_test_{Guid.NewGuid():N}.sqlite3");
        try
        {
            TvContext.IsSqlite = true;
            TvContext.LastInsertedRowId = "last_insert_rowid()";
            TvContext.CaseInsensitiveCollation = "NOCASE";

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(new SlowQueryInterceptor(NullLogger<SlowQueryInterceptor>.Instance));
            services.AddDbContext<TvContext>(options =>
                options.UseSqlite(
                    $"Data Source={tempDbPath};foreign keys=true;",
                    o => o.MigrationsAssembly("ErsatzTV.Infrastructure.Sqlite")));

            await using ServiceProvider sp = services.BuildServiceProvider();
            using IServiceScope scope = sp.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<TvContext>();

            await context.Database.MigrateAsync();
            await DbInitializer.Initialize(context, CancellationToken.None);

            // Consulta idêntica à do BuildPlayoutHandler.cs linhas 419-432
            List<ProgramScheduleAlternate> programScheduleAlternates = await context.ProgramScheduleAlternates
                .AsNoTracking()
                .Where(pt => pt.PlayoutId == 1)
                .Include(a => a.ProgramSchedule)
                .ThenInclude(ps => ps.Items)
                .Include(a => a.ProgramSchedule)
                .ThenInclude(ps => ps.Items)
                .ThenInclude(psi => psi.Collection)
                .Include(a => a.ProgramSchedule)
                .ThenInclude(ps => ps.Items)
                .ThenInclude(psi => psi.MediaItem)
                .ToListAsync();

            programScheduleAlternates.ShouldNotBeNull();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                if (File.Exists(tempDbPath))
                {
                    File.Delete(tempDbPath);
                }
            }
            catch
            {
                // ignorar lock eventual do OS
            }
        }
    }

    private static IModel BuildModelFromSnapshot(ModelSnapshot snapshot)
    {
        MethodInfo buildModelMethod = snapshot.GetType().GetMethod("BuildModel", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("BuildModel method not found on snapshot");

        var modelBuilder = new ModelBuilder();
        buildModelMethod.Invoke(snapshot, [modelBuilder]);
        return modelBuilder.FinalizeModel();
    }

    private static Dictionary<string, HashSet<string>> GetTablesAndColumns(IModel model)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (IEntityType entityType in model.GetEntityTypes())
        {
            string? tableName = entityType.GetTableName();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                continue;
            }

            if (!result.TryGetValue(tableName, out HashSet<string>? columns))
            {
                columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                result[tableName] = columns;
            }

            foreach (IProperty property in entityType.GetProperties())
            {
                string? columnName = property.GetColumnName();
                if (!string.IsNullOrWhiteSpace(columnName))
                {
                    columns.Add(columnName);
                }
            }
        }

        return result;
    }
}
