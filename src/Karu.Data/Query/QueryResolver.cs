using System.Globalization;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// Validates list parameters against an entity and produces a ResolvedQuery: all columns, sort restricted
/// to the entity's fields, id as tie-break, page size default 20 and cap 100.
/// </summary>
public static class QueryResolver
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static QueryResolution ListQuery(EntityDef entity, ListRequest request)
    {
        var errors = new List<QueryError>();

        var page = 1;
        if (request.Page is not null && !(TryInt(request.Page, out page) && page >= 1))
            errors.Add(new("page", "invalid", "page must be a whole number of 1 or more."));

        var size = DefaultPageSize;
        if (request.Size is not null && !(TryInt(request.Size, out size) && size is >= 1 and <= MaxPageSize))
            errors.Add(new("size", "invalid", $"size must be a whole number from 1 to {MaxPageSize}."));

        var sortName = request.Sort ?? "id";
        var sortField = sortName == entity.DeletedAt.Name ? null : entity.Field(sortName);
        if (sortField is null)
            errors.Add(new("sort", "unknownField", $"{entity.Name} has no field '{sortName}' to sort by."));

        var descending = false;
        if (request.Dir is not null)
        {
            if (request.Dir == "asc") { }
            else if (request.Dir == "desc") descending = true;
            else errors.Add(new("dir", "invalid", "dir must be 'asc' or 'desc'."));
        }

        if (errors.Count > 0) return new QueryResolution(null, page, size, errors);

        var select = entity.Fields.Where(f => f.Name != entity.DeletedAt.Name).Select(Resolve).ToList();
        var sort = new List<ResolvedSort> { new(Resolve(sortField!), descending) };
        if (sortField!.Name != entity.Id.Name) sort.Add(new ResolvedSort(Resolve(entity.Id), false));

        var query = new ResolvedQuery(entity.Table, select, null, sort, size, (page - 1) * size);
        return new QueryResolution(query, page, size, []);
    }

    private static ResolvedField Resolve(FieldDef f) => new(f.Name, f.Column, f);

    private static bool TryInt(string s, out int value) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
