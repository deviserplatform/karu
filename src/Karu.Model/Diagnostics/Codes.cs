namespace Karu.Model.Diagnostics;

/// <summary>Every diagnostic code with its meaning. Ranges: 1xx YAML, 2xx schema, 3xx values, 5xx duplicates,
/// 6xx layout and version, 7xx infrastructure and dialect limits.</summary>
public static class Codes
{
    // 1xx YAML syntax and safety
    /// <summary>The file is not valid YAML (syntax error, tab indentation, unclosed bracket).</summary>
    public const string YamlSyntax = "KARU101";
    /// <summary>The file holds more than one YAML document.</summary>
    public const string MultipleDocuments = "KARU103";
    /// <summary>A mapping key is a list or mapping instead of a name.</summary>
    public const string KeyNotName = "KARU104";
    /// <summary>Anchors, aliases and merge keys are not allowed in models.</summary>
    public const string AnchorOrMerge = "KARU105";

    // 2xx schema validation
    /// <summary>A key is not allowed here.</summary>
    public const string UnknownKey = "KARU201";
    /// <summary>A required key is missing.</summary>
    public const string MissingRequired = "KARU202";
    /// <summary>A value has the wrong type.</summary>
    public const string WrongType = "KARU203";
    /// <summary>A value is not one of the allowed values.</summary>
    public const string NotAllowedValue = "KARU204";
    /// <summary>A name or value does not match the required pattern.</summary>
    public const string BadPattern = "KARU205";
    /// <summary>A list or block that must not be empty (or a number out of range) is invalid.</summary>
    public const string OutOfRange = "KARU206";
    /// <summary>Any other schema violation.</summary>
    public const string SchemaOther = "KARU299";

    // 3xx values and names
    /// <summary>precision or scale on a field that is not decimal.</summary>
    public const string DecimalOnly = "KARU301";
    /// <summary>An enum field has no values.</summary>
    public const string EnumNeedsValues = "KARU302";
    /// <summary>A decimal scale is larger than its precision.</summary>
    public const string ScaleExceedsPrecision = "KARU303";
    /// <summary>A field is named id, which the platform provides.</summary>
    public const string ReservedFieldId = "KARU304";
    /// <summary>A feature, entity, field or enum value name has the wrong casing.</summary>
    public const string NameCasing = "KARU305";
    /// <summary>A table name would start with the reserved karu_ prefix.</summary>
    public const string ReservedTable = "KARU306";
    /// <summary>A field is named deletedAt, which the platform provides.</summary>
    public const string ReservedFieldDeletedAt = "KARU307";
    /// <summary>A field declares neither or both of type and ref.</summary>
    public const string TypeOrRef = "KARU308";
    /// <summary>A reference field declares a key that applies to typed fields only (unique, min, max, values, precision, scale).</summary>
    public const string NotForReference = "KARU309";
    /// <summary>A reference (ref, query from) names no entity in the feature, or an unknown feature.</summary>
    public const string ReferenceUnresolved = "KARU310";
    /// <summary>A reference names an element that is not an entity, e.g. a query.</summary>
    public const string ReferenceNotEntity = "KARU311";
    /// <summary>A query path (select, where, orderBy) names a field the entity does not have.</summary>
    public const string QueryPathUnresolved = "KARU320";
    /// <summary>A query path continues after a field that is not a reference.</summary>
    public const string PathNotReference = "KARU321";
    /// <summary>A condition value or operator does not fit the type of the path's field.</summary>
    public const string ConditionValue = "KARU322";
    /// <summary>A query uses a { param: ... } value; query parameters are not supported yet.</summary>
    public const string QueryParamNotSupported = "KARU323";

    // 5xx duplicates
    /// <summary>A key is defined twice in the same block.</summary>
    public const string DuplicateKey = "KARU501";
    /// <summary>A feature is listed twice in app.yaml.</summary>
    public const string DuplicateFeature = "KARU503";
    /// <summary>Two entities map to the same table, or two fields of an entity to the same column.</summary>
    public const string StorageCollision = "KARU504";
    /// <summary>An entity and a query of the same feature share a name.</summary>
    public const string DuplicateElementName = "KARU505";

    // 6xx layout and version
    /// <summary>A feature listed in app.yaml has no folder or no app file.</summary>
    public const string FeatureMissing = "KARU601";
    /// <summary>A feature folder exists but app.yaml does not list it (warning).</summary>
    public const string UnlistedFeature = "KARU602";
    /// <summary>schemaVersion is missing, quoted, not a number or unsupported.</summary>
    public const string SchemaVersion = "KARU603";
    /// <summary>A file in a feature folder is not part of the layout (warning).</summary>
    public const string StrayFile = "KARU604";
    /// <summary>UI model files (*.ui.yaml) are not supported yet.</summary>
    public const string UiNotSupported = "KARU605";
    /// <summary>The model folder has no app.yaml.</summary>
    public const string ManifestMissing = "KARU606";

    // 7xx infrastructure and dialect limits
    /// <summary>infra/datasources.yaml is missing.</summary>
    public const string DatasourcesMissing = "KARU701";
    /// <summary>The data source dialect is neither sqlite nor postgresql.</summary>
    public const string UnsupportedDialect = "KARU702";
    /// <summary>A decimal precision is above what a declared dialect stores exactly.</summary>
    public const string PrecisionAboveDialect = "KARU703";
    /// <summary>A data source declares a key of the other dialect (file on postgresql, connectionEnv on sqlite).</summary>
    public const string KeyOfOtherDialect = "KARU704";
    /// <summary>infra/datasources.yaml does not declare the data source named default.</summary>
    public const string DefaultDatasourceMissing = "KARU705";
}
