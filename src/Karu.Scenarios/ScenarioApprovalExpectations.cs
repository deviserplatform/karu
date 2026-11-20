using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

public static class ScenarioApprovalExpectations
{
    public static ScenarioMismatch? Check(ScenarioContext context, string feature, ScenarioMap expected, DbConnection connection, DbTransaction transaction)
    {
        var selector = (ScenarioScalar)expected["record"]!;
        var name = ((ScenarioScalar)expected["step"]!).Text;
        var state = ((ScenarioScalar)expected["state"]!).Text;
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        var definitions = context.Model.Approvals.Where(d => d.Feature == feature && d.Steps.Any(s => s.Name == name)).ToArray();
        var targets = definitions.Select(d => d.Entity).Distinct(StringComparer.Ordinal)
            .SelectMany(n => resolver.Find(context.Model.FindEntity(n)!, selector, connection, transaction).Select(id => (Entity: n, Id: id))).ToArray();
        if (targets.Length != 1) return Problem("Matched " + targets.Length + " distinct live approval targets.");
        var repository = new ApprovalRepository(context.Provider);
        var requests = definitions.Where(d => d.Entity == targets[0].Entity)
            .Select(d => repository.FindDefinition(connection, transaction, d.QualifiedName)).Where(d => d != null)
            .SelectMany(d => repository.Requests(connection, transaction, d!.Id, targets[0].Id)).ToArray();
        if (requests.Length != 1) return Problem("Matched " + requests.Length + " approval requests; history is not selected by latest/first.");
        var step = repository.Steps(connection, transaction, requests[0].Id).SingleOrDefault(s => s.StepName == name);
        if (step == null) return Problem("The stored request has no step '" + name + "'.");
        var projected = step.Status == "Active" ? "Requested" : requests[0].Status == "Rejected" &&
            repository.Assignments(connection, transaction, step.Id).Any(a => a.Status == "Rejected") ? "Rejected" : step.Status;
        return projected == state ? null : Problem("Approval step state: " + projected + ".");

        ScenarioMismatch Problem(string actual) => new(ScenarioLocation.At(expected.Source), "exactly one approval step matching " + ScenarioText.Format(expected), actual);
    }
}
