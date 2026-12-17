namespace Karu.Metamodel;

/// <summary>A result column of a sql query: its name (camelCase) and a synthetic field carrying the type (and the
/// scale of a decimal).</summary>
public sealed record SqlColumnDef(string Name, FieldDef Field);

/// <summary>One developer-written SQL file of a sql query.</summary>
/// <param name="Path">Path relative to the model root, e.g. features/catalogue/BrandSummary.sqlite.sql.</param>
/// <param name="Text">The file's text, UTF-8, line ends normalised to <c>\n</c>.</param>
public sealed record SqlFileDef(string Path, string Text);

/// <summary>A named, read-only query written as SQL (design D3). It is a plain record of what the model declares; the
/// rules of D7 and D8 check its meaning.</summary>
/// <param name="Name">Query name, e.g. BrandSummary.</param>
/// <param name="Feature">Feature folder name, e.g. catalogue.</param>
/// <param name="File">Base name of the sql files (the <c>sql</c> key), e.g. BrandSummary.</param>
/// <param name="Params">Declared parameters in declaration order.</param>
/// <param name="Columns">Result columns in declaration order; never empty.</param>
/// <param name="Reads">Qualified names of the entities the SQL reads (e.g. Catalogue.Product); never empty.</param>
/// <param name="Unfiltered">True when the author accepted that no row filter applies to the entities read.</param>
/// <param name="MaxRows">The row cap, 1 to <see cref="MaxMaxRows"/>.</param>
/// <param name="Roles">The roles that may run the query (its permission entry).</param>
/// <param name="Files">The SQL file per dialect name (sqlite, postgresql); never empty. A sqlserver data source runs no sql query yet (KARU727).</param>
public sealed record SqlQueryDef
{
    public const int DefaultMaxRows = 1000;
    public const int MaxMaxRows = 10000;
    public const int DefaultScale = 2;

    /// <exception cref="ArgumentException">Columns, Reads or Files is empty; MaxRows is outside 1 to 10000; a column's
    /// field is of type Ref, Enum, Value or Id.</exception>
    public SqlQueryDef(string Name, string Feature, string File, IReadOnlyList<QueryParamDef> Params,
        IReadOnlyList<SqlColumnDef> Columns, IReadOnlyList<string> Reads, bool Unfiltered, int MaxRows,
        IReadOnlyList<string> Roles, IReadOnlyDictionary<string, SqlFileDef> Files)
    {
        if (Columns.Count == 0) throw new ArgumentException($"Sql query '{Name}' needs at least one column", nameof(Columns));
        if (Reads.Count == 0) throw new ArgumentException($"Sql query '{Name}' needs at least one entity in reads", nameof(Reads));
        if (Files.Count == 0) throw new ArgumentException($"Sql query '{Name}' needs at least one sql file", nameof(Files));
        if (MaxRows is < 1 or > MaxMaxRows)
            throw new ArgumentException($"Sql query '{Name}': maxRows must be 1 to {MaxMaxRows}, not {MaxRows}", nameof(MaxRows));
        foreach (var c in Columns)
            if (c.Field.Type is FieldType.Ref or FieldType.Enum or FieldType.Value or FieldType.Id)
                throw new ArgumentException($"Sql query '{Name}': column '{c.Name}' cannot be of type {c.Field.Type}", nameof(Columns));
        this.Name = Name;
        this.Feature = Feature;
        this.File = File;
        this.Params = Array.AsReadOnly(Params.ToArray());
        this.Columns = Array.AsReadOnly(Columns.ToArray());
        this.Reads = Array.AsReadOnly(Reads.ToArray());
        this.Unfiltered = Unfiltered;
        this.MaxRows = MaxRows;
        this.Roles = Array.AsReadOnly(Roles.ToArray());
        this.Files = Files;
    }

    public string Name { get; }
    public string Feature { get; }
    public string File { get; }
    public IReadOnlyList<QueryParamDef> Params { get; }
    public IReadOnlyList<SqlColumnDef> Columns { get; }
    public IReadOnlyList<string> Reads { get; }
    public bool Unfiltered { get; }
    public int MaxRows { get; }
    public IReadOnlyList<string> Roles { get; }
    public IReadOnlyDictionary<string, SqlFileDef> Files { get; }

    /// <summary>Feature qualifier and name, e.g. Catalogue.BrandSummary.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>Label key <c>&lt;feature&gt;.queries.&lt;Query&gt;</c>, text such as "Brand summary".</summary>
    public Label Label => new($"{Feature}.queries.{Name}", Naming.LabelText(Name));

    /// <summary>A parameter by name, or null.</summary>
    public QueryParamDef? FindParam(string name) => Params.FirstOrDefault(p => p.Name == name);
}
