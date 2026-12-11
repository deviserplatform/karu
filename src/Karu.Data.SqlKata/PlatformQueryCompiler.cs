using global::SqlKata.Compilers;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.SqlKata;

/// <summary>Compiles neutral fixed-platform operations with the same dialect compiler as application queries.</summary>
public sealed class PlatformQueryCompiler(KataDialect dialect = KataDialect.Sqlite, PlatformNames? names = null)
{
    private readonly PlatformNames _names = names ?? PlatformNames.Default;

    public CompiledSql Compile(PlatformQuery query)
    {
        if (query.Columns.Count == 0) throw new ArgumentException("Platform query requires columns.", nameof(query));
        PlatformSchema.Validate(query.Table, query.Columns);
        var q = new global::SqlKata.Query(_names.Table(query.Table));
        if (!query.Count) q.Select(query.Columns.Select(PlatformSchema.ColumnName).ToArray());
        if (query.EqualityColumn is { } column) Filter(q, query.Table, [(column, query.EqualityValue)]);
        if (query.Conditions is { } conditions) Filter(q, query.Table, conditions);
        if (query.Ranges is { } ranges) FilterRanges(q, query.Table, ranges);
        if (query.Count) return CompileQuery(q.AsCount());
        if (query.Offset is { } offset)
        {
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(query));
            if (offset > 0) q.Offset(offset);
        }
        if (query.OrderBy is { } order)
        {
            PlatformSchema.Validate(query.Table, order.Select(item => item.Column));
            foreach (var item in order)
                if (item.Descending) q.OrderByDesc(PlatformSchema.ColumnName(item.Column));
                else q.OrderBy(PlatformSchema.ColumnName(item.Column));
        }
        if (query.Limit is { } limit)
        {
            if (limit < 1) throw new ArgumentOutOfRangeException(nameof(query));
            q.Limit(limit);
        }
        return CompileQuery(q);
    }

    public CompiledSql Compile(PlatformUpdate update)
    {
        PlatformSchema.ValidateUpdate(update);
        var q = new global::SqlKata.Query(_names.Table(update.Table));
        Filter(q, update.Table, update.Conditions);
        if (update.Ranges is { } ranges) FilterRanges(q, update.Table, ranges);
        return CompileQuery(q.AsUpdate(update.Values.ToDictionary(pair => PlatformSchema.ColumnName(pair.Key), pair => pair.Value)));
    }

    /// <summary>Fixed platform joins plus validated model-owned live-target EXISTS branches. All data values,
    /// including roles and registry names, are bound. One predicate builder serves both count and items.</summary>
    public CompiledSql Compile(ApprovalPendingQuery query)
    {
        if (query.ApproverId <= 0 || query.Page < 1 || query.Size is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(query));
        var q = new global::SqlKata.Query($"{_names.Table(PlatformTable.ApprovalAssignment)} as a")
            .Join($"{_names.Table(PlatformTable.ApprovalStep)} as s", "s.id", "a.step_id")
            .Join($"{_names.Table(PlatformTable.ApprovalRequest)} as r", "r.id", "s.request_id")
            .Join($"{_names.Table(PlatformTable.ApprovalDefinition)} as d", "d.id", "r.definition_id")
            .Join($"{_names.Table(PlatformTable.EntityType)} as e", "e.id", "d.entity_type_id")
            .Where("a.approver_id", query.ApproverId).Where("a.status", "Pending")
            .Where("s.status", "Active").Where("r.status", "Pending")
            .Where(eligible => eligible.Where(approver => approver.Where("a.source", "Approver").Where(source =>
                    source.Where("s.approver_kind", "Resolver").OrWhere(role =>
                        role.Where("s.approver_kind", "Role").WhereIn("s.approver_role", query.CurrentRoles))))
                .OrWhere(escalation => escalation.Where("a.source", "Escalation").WhereIn("s.escalate_role", query.CurrentRoles)));
        if (query.ReadableEntities.Count == 0) q.WhereIn("e.id", Array.Empty<long>());
        else q.Where(targets =>
        {
            foreach (var entity in query.ReadableEntities)
                targets.OrWhere(target => target.Where("e.qualified_name", entity.QualifiedName)
                    .WhereExists(Exists(entity)));
            return targets;
        });
        if (query.Count) return CompileQuery(q.AsCount());
        q.Select("a.id as assignment_id", "r.id as request_id", "d.qualified_name as definition", "e.qualified_name as entity",
            "r.record_key", "s.step_name", "r.requested_at", "r.model_commit");
        q.OrderBy("r.requested_at", "a.id");
        var offset = ((long)query.Page - 1) * query.Size;
        // SqlKata's offset is Int32. A valid far-away page is empty, not an overflowing/negative offset or a 500.
        if (offset > int.MaxValue) q.WhereIn("a.id", Array.Empty<long>());
        else q.Offset((int)offset);
        return CompileQuery(q.Limit(query.Size));
    }

    /// <summary>The live target record of an approval request: the key column, as text, equals <c>r.record_key</c> and the target's live
    /// condition holds (managed: <c>deleted_at IS NULL</c>; mapped: its timestamp or flag column, or none).</summary>
    private global::SqlKata.Query Exists(Karu.Metamodel.EntityDef entity)
    {
        var exists = new global::SqlKata.Query(SqlKataQueryCompiler.Qualified(entity.Schema, entity.Table) + " as b")
            .Select("b." + entity.Id.Column).WhereRaw(KeyEqualsSql(dialect, entity.Id.Column));
        if (entity.HasDeletedAt) return exists.WhereNull("b.deleted_at");
        var soft = entity.SoftDelete;
        switch (soft.Kind)
        {
            case Karu.Metamodel.SoftDeleteKind.None: return exists;
            case Karu.Metamodel.SoftDeleteKind.Timestamp: return exists.WhereNull("b." + soft.Column);
            case Karu.Metamodel.SoftDeleteKind.Flag: return exists.WhereRaw(SqlKataQueryCompiler.NotTrueSql(dialect, "b", soft.Column!));
            default: throw new NotSupportedException(soft.Kind.ToString());
        }
    }

    /// <summary>The key comparison of the pending-approval <c>EXISTS</c> (design D12): the target's key as canonical text equals the
    /// stored key text. PostgreSQL names the collation so a mapped column of another collation cannot fail; its <c>text</c> cast drops
    /// the padding of <c>char(n)</c>.</summary>
    private static string KeyEqualsSql(KataDialect dialect, string column) => dialect switch
    {
        KataDialect.PostgreSql => $"CAST([b].[{column}] AS text) COLLATE \"C\" = [r].[record_key]",
        KataDialect.Sqlite => $"CAST([b].[{column}] AS TEXT) = [r].[record_key]",
        KataDialect.SqlServer => $"CAST([b].[{column}] AS nvarchar(450)) = [r].[record_key]",
        _ => throw new NotSupportedException(dialect.ToString()),
    };

    private static void Filter(global::SqlKata.Query query, PlatformTable table, IReadOnlyList<(PlatformColumn Column, object? Value)> conditions)
    {
        PlatformSchema.Validate(table, conditions.Select(condition => condition.Column));
        foreach (var condition in conditions) query.Where(PlatformSchema.ColumnName(condition.Column), condition.Value);
    }

    private static void FilterRanges(global::SqlKata.Query query, PlatformTable table, IReadOnlyList<PlatformRange> ranges)
    {
        PlatformSchema.Validate(table, ranges.Select(range => range.Column));
        foreach (var range in ranges)
            query.Where(PlatformSchema.ColumnName(range.Column), range.Operator switch
            {
                PlatformOperator.LessThan => "<", PlatformOperator.LessOrEqual => "<=",
                PlatformOperator.GreaterThan => ">", PlatformOperator.GreaterOrEqual => ">=",
                _ => throw new ArgumentOutOfRangeException(nameof(ranges))
            }, range.Value);
    }

    private CompiledSql CompileQuery(global::SqlKata.Query query)
    {
        Compiler compiler = dialect switch
        {
            KataDialect.Sqlite => new SqliteCompiler(), KataDialect.PostgreSql => new PostgresCompiler(),
            KataDialect.SqlServer => new SqlServerCompiler(), _ => throw new ArgumentOutOfRangeException(nameof(dialect))
        };
        var result = compiler.Compile(query);
        return new CompiledSql(result.Sql, result.NamedBindings.ToDictionary(pair => pair.Key.TrimStart('@'), pair => (object?)pair.Value));
    }
}
