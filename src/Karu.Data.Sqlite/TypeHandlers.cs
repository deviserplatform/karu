using System.Data;
using System.Globalization;
using Dapper;

namespace Karu.Data.Sqlite;

/// <summary>Dapper handlers so Guid and UTC DateTime properties of platform models round-trip as text on SQLite.</summary>
internal static class TypeHandlers
{
    private static int _done;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        SqlMapper.AddTypeHandler(new GuidTextHandler());
        SqlMapper.AddTypeHandler(new UtcDateTimeHandler());
    }

    private sealed class GuidTextHandler : SqlMapper.TypeHandler<Guid>
    {
        public override void SetValue(IDbDataParameter parameter, Guid value)
        {
            parameter.DbType = DbType.String;
            parameter.Value = value.ToString("D");
        }

        public override Guid Parse(object value) => value is string s ? Guid.Parse(s) : (Guid)value;
    }

    private sealed class UtcDateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(IDbDataParameter parameter, DateTime value)
        {
            parameter.DbType = DbType.String;
            parameter.Value = value.ToUniversalTime().ToString(SqliteValueConverter.DateTimeFormat, CultureInfo.InvariantCulture);
        }

        public override DateTime Parse(object value) =>
            DateTime.SpecifyKind(
                DateTime.ParseExact((string)value, [SqliteValueConverter.DateTimeFormat, "yyyy-MM-dd HH:mm:ss"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None),
                DateTimeKind.Utc);
    }
}
