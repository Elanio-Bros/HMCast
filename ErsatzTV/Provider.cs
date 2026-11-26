using Dapper;
using ErsatzTV.Infrastructure.Sqlite;
using ErsatzTV.Infrastructure.Sqlite.Data;

namespace ErsatzTV;

public record Provider(string Name, string Assembly)
{
    public static readonly Provider Sqlite = new(nameof(Sqlite), typeof(Marker).Assembly.GetName().Name!);

    public static readonly Provider MySql = new(
        nameof(MySql),
        typeof(Infrastructure.MySql.Marker).Assembly.GetName().Name!);

    public static void RegisterSqliteTypeHandlers()
    {
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new GuidHandler());
        SqlMapper.AddTypeHandler(new TimeSpanHandler());
    }
}
