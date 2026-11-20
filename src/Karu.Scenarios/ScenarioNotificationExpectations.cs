using System.Data.Common;
using Dapper;
using Karu.Data.Platform;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

public static class ScenarioNotificationExpectations
{
    public static ScenarioMismatch? Check(ScenarioContext context, ScenarioMap expected, DbConnection connection, DbTransaction transaction)
    {
        var to = expected["to"]!;
        var subject = to is ScenarioScalar user ? ScenarioIdentity.DevSubject(user.Text)
            : ScenarioIdentity.RoleSubject(((ScenarioScalar)((ScenarioMap)to)["role"]!).Text);
        var recipient = context.Identities.Single(i => i.Subject == subject);
        var text = ((ScenarioScalar)expected["message"]!).Text;
        var sql = context.Provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.Notification, [PlatformColumn.Id],
            Conditions: [(PlatformColumn.RecipientId, recipient.UserId), (PlatformColumn.MessageText, text)], Count: true));
        var count = connection.ExecuteScalar<long>(sql.Sql, new DynamicParameters(sql.Parameters), transaction);
        return count == 1 ? null : new(ScenarioLocation.At(expected.Source), "exactly one stored notification matching " + ScenarioText.Format(expected), $"Matched {count} stored notifications.");
    }
}
