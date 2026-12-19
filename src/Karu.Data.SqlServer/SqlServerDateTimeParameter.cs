using System.Data;
using System.Data.Common;
using System.Globalization;
using Dapper;

namespace Karu.Data.SqlServer;

/// <summary>
/// A UTC time bound to a column without a time zone (<c>datetime2</c>, <c>datetime</c>, <c>smalldatetime</c>), design D8.
/// The value has Kind Unspecified: the wall time is UTC. It binds as <see cref="DbType.DateTime2"/> for a
/// <c>datetime2</c> column and as <see cref="DbType.DateTime"/> for <c>datetime</c> and <c>smalldatetime</c>, so the driver sends
/// the column's own type and an index on the column stays usable (a <c>datetimeoffset</c> parameter would convert the column).
/// A record, so two equal parameters compare equal like the plain values of the other providers.
/// </summary>
/// <param name="Value">The UTC wall time, Kind Unspecified.</param>
/// <param name="DbType"><see cref="System.Data.DbType.DateTime2"/> or <see cref="System.Data.DbType.DateTime"/>.</param>
public sealed record SqlServerDateTimeParameter(DateTime Value, DbType DbType) : SqlMapper.ICustomQueryParameter
{
    public void AddParameter(IDbCommand command, string name)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType;
        parameter.Value = Value;
        command.Parameters.Add(parameter);
    }

    /// <summary>The text golden printers show: <c>2026-01-02 03:04:05.123 (DateTime2)</c>.</summary>
    public override string ToString() =>
        Value.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + " (" + DbType + ")";
}
