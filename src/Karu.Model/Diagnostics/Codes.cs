namespace Karu.Model.Diagnostics;

/// <summary>Every diagnostic code with its meaning. Ranges: 1xx YAML, 2xx schema, 3xx values, 4xx UI references, 5xx duplicates,
/// 6xx layout and version, 7xx infrastructure and dialect limits, 8xx state machines, commands and permissions,
/// 9xx contracts and extensions.</summary>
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
    /// <summary>A feature, entity, field, enum value, query or page name has the wrong casing.</summary>
    public const string NameCasing = "KARU305";
    /// <summary>A table name would start with the reserved karu_ prefix.</summary>
    public const string ReservedTable = "KARU306";
    /// <summary>A field is named deletedAt, which the platform provides.</summary>
    public const string ReservedFieldDeletedAt = "KARU307";
    /// <summary>A field declares none or more than one of type, ref and value.</summary>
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
    /// <summary>An enum field's default is not one of its values, or a field that is not an enum declares a default.</summary>
    public const string DefaultValue = "KARU312";
    /// <summary>A renamedFrom hint that names the field itself, another declared field of the entity, or a platform
    /// field (id, deletedAt); an old name given by two fields of one entity; or renamedFrom on a command input.</summary>
    public const string RenameHint = "KARU313";
    /// <summary>A registry-only entity/approval rename hint names itself, a current declaration, a duplicate old claim
    /// or a rename cycle. Local old names are qualified with the current feature.</summary>
    public const string RegistryRenameHint = "KARU314";
    /// <summary>A { param: ... } value where conditions take no parameters: views, field conditions, <c>availableWhen</c>
    /// and approval <c>when</c>. Only a query's <c>where</c> reads parameters (see <see cref="QueryParam"/>).</summary>
    public const string QueryParamNotSupported = "KARU323";
    /// <summary>A query parameter declaration or use: both or neither of <c>type</c> and <c>ref</c>, an unresolved
    /// <c>ref</c>, an undeclared or unused parameter, a parameter used where its type does not fit, as a list of
    /// <c>in</c> or against an enum field (design D6).</summary>
    public const string QueryParam = "KARU325";
    /// <summary>The keyword shape of a query: YAML keys (<c>from</c>, <c>select</c>, <c>where</c>, <c>orderBy</c>) on a
    /// sql query, sql keys (<c>columns</c>, <c>reads</c>, <c>unfiltered</c>, <c>maxRows</c>) on a YAML query, or neither
    /// <c>from</c> and <c>select</c> nor <c>sql</c>.</summary>
    public const string SqlQueryShape = "KARU326";
    /// <summary>A problem in a <c>.sql</c> file of a sql query: missing for a declared dialect, more than one statement,
    /// not starting with <c>select</c> or <c>with</c>, an undeclared or unused <c>@name</c>, a table the query does not
    /// list in <c>reads</c>, or a platform table (design D7).</summary>
    public const string SqlFile = "KARU327";
    /// <summary>A contextual scenario name, storage literal or semantic use is invalid.</summary>
    public const string ScenarioReference = "KARU328";
    /// <summary>A short field (<c>Name</c>, <c>Name?</c>) or <c>type: Name</c> names no built-in type, named type, entity
    /// or value object of the feature (or the named feature), with did-you-mean (add-field-types design D4); or a
    /// value-object part names an entity or a value object.</summary>
    public const string TypeUnresolved = "KARU329";
    /// <summary>A field that uses a named type declares a key the type fixes (<c>values</c>, <c>precision</c>,
    /// <c>scale</c>), or widens the type's <c>min</c> or <c>max</c> (add-field-types design D2).</summary>
    public const string TypeFieldOverride = "KARU330";
    /// <summary>A named type has the name of an entity or a value object of the same feature, so a short field could
    /// not tell them apart (add-field-types design D4).</summary>
    public const string TypeNameClash = "KARU331";
    /// <summary>An ownership's <c>field</c> names no declared field, or a field that is not a writable string field
    /// (computed, a reference or value field, another type, or one with <c>default</c>, <c>readonlyWhen</c> or
    /// <c>requiredWhen</c>) (add-record-ownership design D1).</summary>
    public const string OwnershipField = "KARU332";
    /// <summary>An ownership's <c>via</c> names no declared reference field, or a reference to an entity without an
    /// ownership by <c>field</c> (add-record-ownership design D1).</summary>
    public const string OwnershipVia = "KARU333";
    /// <summary>An ownership declares both or neither of <c>field</c> and <c>via</c>, <c>staff</c> with <c>via</c>, or is
    /// declared on a child entity (add-record-ownership design D1).</summary>
    public const string OwnershipShape = "KARU334";
    /// <summary>A command's <c>sets</c> targets the owner field of its entity, which only the platform sets
    /// (add-record-ownership design D4).</summary>
    public const string OwnerSet = "KARU335";
    /// <summary>A command's <c>idempotent</c> is on a <c>kind</c> command, or names no declared, required string input
    /// (add-idempotent-commands design D1).</summary>
    public const string IdempotentKey = "KARU336";
    /// <summary>A collection's <c>key</c> names no required, non-computed scalar field of the child entity of type ref,
    /// string, int, enum or date (add-collection-commands design D2).</summary>
    public const string CollectionKey = "KARU337";
    /// <summary>A command's <c>collection</c> block is invalid: a kind command, an unknown collection or one without a key,
    /// a declared input, sets, transition or idempotent beside it, a bad merge or fields entry, a required child field
    /// that nothing fills, or a new-key input named like a child field (add-collection-commands design D3).</summary>
    public const string CollectionCommand = "KARU338";
    /// <summary>A snapshot field is invalid: its path does not start with a reference of the entity, goes through a field
    /// that is not a reference, or does not end at a stored scalar field or a value-object part (with did-you-mean); it
    /// declares a key other than <c>renamedFrom</c>; it is a command input, a <c>sets</c> target, an ownership
    /// <c>field</c> or a collection <c>key</c>; or snapshots lead back to themselves (add-reference-snapshot design D1).</summary>
    public const string SnapshotField = "KARU339";
    /// <summary>A reference condition (<c>refWhen</c>) is invalid: it uses a parameter, a path the target does not have
    /// or a value that does not fit, or it is on a field that is not a reference, on a snapshot or on a command input
    /// (add-reference-snapshot design D5).</summary>
    public const string ReferenceCondition = "KARU340";
    /// <summary>An entity's <c>id:</c> breaks a rule the schema cannot express: a string id without <c>max</c> or not assigned,
    /// <c>max</c> on a uuid or int id, or an assigned id on a child entity (add-record-keys design D7).</summary>
    public const string IdDeclaration = "KARU341";
    /// <summary>An entity's <c>key:</c> (a composite key) breaks a rule: a part that is unknown, repeated, not required,
    /// computed or of an unsupported type; <c>id:</c> and <c>key:</c> together; a reference, query <c>from</c>, command or
    /// approval <c>on</c> that names a composite-keyed entity; <c>children:</c> on one; or one as a child of anything but a
    /// single-key root (add-composite-keys design D6).</summary>
    public const string CompositeKeyDeclaration = "KARU342";
    /// <summary>A value field names a value object that is not declared in the feature (or the named feature), with
    /// did-you-mean.</summary>
    public const string ValueObjectUnresolved = "KARU315";
    /// <summary>A value field where only scalar fields are allowed: a command input, an event payload field, a
    /// <c>sets</c> target, <c>unique</c> on a value field, or a path that ends at a value field instead of a part.</summary>
    public const string ValueFieldMisuse = "KARU316";
    /// <summary>An invalid child collection: children without <c>aggregate: true</c>, a child that is not an entity of
    /// the root's feature, a child that owns children, a child in two collections, or a child field named like its owner
    /// field.</summary>
    public const string ChildCollectionInvalid = "KARU317";
    /// <summary>A child entity used on its own: as a reference target, query <c>from</c>, command or approval
    /// <c>on</c>, permission entry, state machine, or with its own <c>readonlyWhen</c>; children are reached through
    /// their root.</summary>
    public const string ChildEntityMisuse = "KARU318";
    /// <summary>A field condition used where it does not apply: <c>requiredWhen</c> on a command input, on a field that
    /// is already <c>required</c>, on a computed field or on a child entity's field; <c>readonlyWhen</c> on a command
    /// input, on a state field or on a computed field (the keyword is named as written).</summary>
    public const string FieldConditionMisuse = "KARU319";
    /// <summary>A <c>requiredWhen</c> path that is not one of the entity's own fields or value parts (it goes through a
    /// reference), so the browser could not evaluate it on the form.</summary>
    public const string RequiredWhenPath = "KARU324";

    // 4xx UI file references (checked only when the feature's application and UI files have no errors)
    /// <summary>A grid query, form entity or navigation item names nothing, or an element of the wrong kind (e.g. an
    /// entity where a grid takes a query).</summary>
    public const string UiReferenceUnresolved = "KARU401";
    /// <summary>A grid column that the query does not select, a user filter or section field that does not resolve, or
    /// id/deletedAt used as one.</summary>
    public const string UiFieldUnresolved = "KARU402";
    /// <summary>A list page without grid or with form, a detail page without form or with grid, or a detail page used
    /// as a navigation item.</summary>
    public const string UiPageShape = "KARU403";
    /// <summary>A detail page not named &lt;Entity&gt;Detail or on another feature's entity, a declared
    /// &lt;Entity&gt;Create page, or &lt;Entity&gt;List on a query from another entity.</summary>
    public const string UiPageName = "KARU404";
    /// <summary>A field is listed in two sections of one page.</summary>
    public const string UiFieldTwice = "KARU405";
    /// <summary>An actions hint in a UI file names no command of the feature.</summary>
    public const string UiActionUnresolved = "KARU406";
    /// <summary>A navigation item's <c>view</c> that its page does not declare (did-you-mean, listing the page's views),
    /// or a <c>view</c> on a page that declares no views (computed, create or list page without <c>views</c>).</summary>
    public const string UiViewUnresolved = "KARU407";
    /// <summary>A view condition path that is not one of the page's <c>userFilters</c> (did-you-mean, listing them; the
    /// message says so when the page declares no userFilters).</summary>
    public const string UiViewField = "KARU408";
    /// <summary>A view operator that the user-filter allow-list (<c>FilterOps.ForView</c>) does not offer for the field,
    /// listing the offered ones; also a reference compared with a value, because record ids are not written in YAML
    /// (suggests a user filter on a field of the referenced entity, e.g. brand.name).</summary>
    public const string UiViewOperator = "KARU409";
    /// <summary>A UI page or navigation item names a child entity, which has no pages; its collection is shown on the
    /// root's pages.</summary>
    public const string UiChildEntity = "KARU410";
    /// <summary>A report page (a grid that names a sql query) with <c>userFilters</c> or <c>views</c>, or an
    /// <c>&lt;Entity&gt;List</c> page that names a sql query.</summary>
    public const string UiReportGrid = "KARU411";

    // 5xx duplicates
    /// <summary>A key is defined twice in the same block.</summary>
    public const string DuplicateKey = "KARU501";
    /// <summary>A feature is listed twice in app.yaml.</summary>
    public const string DuplicateFeature = "KARU503";
    /// <summary>Two entities map to the same table, or two fields of an entity to the same column.</summary>
    public const string StorageCollision = "KARU504";
    /// <summary>Two elements of one feature share a name: an entity and a query, or a page and an entity or query.</summary>
    public const string DuplicateElementName = "KARU505";
    /// <summary>Two dev users in infra/identity.yaml share a name.</summary>
    public const string DuplicateDevUser = "KARU506";
    /// <summary>An approval repeats a step name within its ordered steps.</summary>
    public const string DuplicateApprovalStep = "KARU507";

    // 6xx layout and version
    /// <summary>A feature listed in app.yaml has no folder or no app file.</summary>
    public const string FeatureMissing = "KARU601";
    /// <summary>A feature folder exists but app.yaml does not list it (warning).</summary>
    public const string UnlistedFeature = "KARU602";
    /// <summary>schemaVersion is missing, quoted, not a number or unsupported.</summary>
    public const string SchemaVersion = "KARU603";
    /// <summary>A file in a feature folder is not part of the layout (warning). A <c>&lt;File&gt;.&lt;dialect&gt;.sql</c>
    /// file is part of the layout; it is a warning only when no sql query names it or its dialect is not declared by
    /// infra/datasources.yaml.</summary>
    public const string StrayFile = "KARU604";
    // KARU605 (UI model files not supported yet) is retired: <feature>.ui.yaml is part of the layout. Do not reuse it.
    /// <summary>The model folder has no app.yaml.</summary>
    public const string ManifestMissing = "KARU606";
    /// <summary>The theme selected by <c>theme:</c> in app.yaml cannot be read safely: themes/&lt;name&gt;/theme.css is missing,
    /// unreadable, reached through a symbolic link or outside the model folder. Reported at the manifest theme value; the message
    /// is <c>theme '&lt;name&gt;': cannot read themes/&lt;name&gt;/theme.css (&lt;reason&gt;)</c> and never holds an absolute path.</summary>
    public const string ThemeResource = "KARU607";
    /// <summary>A line of the selected theme stylesheet is not in the supported format (custom-property declarations inside
    /// <c>:root</c> and <c>[data-theme="dark"]</c> blocks). Reported at the model-relative stylesheet line and column.</summary>
    public const string ThemeCssLine = "KARU608";

    // 7xx infrastructure and dialect limits
    /// <summary>infra/datasources.yaml is missing.</summary>
    public const string DatasourcesMissing = "KARU701";
    /// <summary>The data source dialect is none of sqlite, postgresql or sqlserver.</summary>
    public const string UnsupportedDialect = "KARU702";
    /// <summary>A decimal precision is above what a declared dialect stores exactly.</summary>
    public const string PrecisionAboveDialect = "KARU703";
    /// <summary>A data source declares a key of the other dialect (file on postgresql, connectionEnv on sqlite).</summary>
    public const string KeyOfOtherDialect = "KARU704";
    /// <summary>infra/datasources.yaml does not declare the data source named default.</summary>
    public const string DefaultDatasourceMissing = "KARU705";
    /// <summary>app.yaml declares roles and infra/identity.yaml is missing, or infra/identity.yaml declares neither
    /// devIdentity nor provider.</summary>
    public const string IdentityMissing = "KARU706";
    /// <summary>infra/notifications.yaml: a default channel that is not declared or is listed twice, no channel (or more
    /// than one) bound to InAppChannel, or the in-app channel missing from the defaults.</summary>
    public const string NotificationBinding = "KARU707";
    /// <summary>infra/connectors.yaml: a binding key that is not a qualified port name or names an undeclared port, a port
    /// that a contract uses and no binding covers (also without the file), or a timeout that is not an ISO 8601 duration
    /// from PT1S to PT30S.</summary>
    public const string ConnectorBinding = "KARU708";
    /// <summary>Startup, not validation: a setting or secret that a bound adapter needs and that has no value in the
    /// configuration, the environment or (in Development) the user secrets store. Names the key or variable, never a
    /// value.</summary>
    public const string SettingMissing = "KARU709";
    /// <summary>infra/jobs.yaml names something that does not exist or may not be used: a job whose contract the file does
    /// not declare, a listed query that is no named query, a listed command that is no custom command, is not written
    /// Feature.Name, needs other than exactly [System] permission, completes an approval (onApproved/onRejected) or is
    /// listed twice (errors); a contract that no job uses (warning).</summary>
    public const string JobReference = "KARU710";
    /// <summary>A job's <c>cron</c> is not a Quartz cron expression (it starts with a seconds field); the message suggests
    /// a fix for a five-field expression.</summary>
    public const string JobSchedule = "KARU711";
    /// <summary>The <c>provider</c> of infra/identity.yaml is invalid in a way the schema cannot say: <c>scopes</c> without
    /// openid, or a scope listed twice.</summary>
    public const string IdentityProvider = "KARU712";
    /// <summary>Startup only: the active dialect's sql statement cannot be prepared, or its result columns differ from
    /// the query's <c>columns</c> (names compared as a set).</summary>
    public const string SqlColumns = "KARU713";

    // 7xx storage mapping (infra/storage/<feature>.yaml)

    /// <summary>A storage file (infra/storage/&lt;name&gt;.yaml) whose name is not a feature listed in app.yaml.</summary>
    public const string StorageFile = "KARU714";
    /// <summary>A storage entry that binds to nothing in the application model: an entity the feature does not declare, a
    /// field the entity does not have, or a computed field that has no column.</summary>
    public const string StorageBinding = "KARU715";
    /// <summary>A mapped entity that does not list everything it stores: <c>table</c>, <c>id</c>, a field, a value-object
    /// part or the owner column of a child entity. Nothing falls back to a derived name.</summary>
    public const string StorageIncomplete = "KARU716";
    /// <summary>A mapped schema, table or column name that is not a valid name: wrong characters, a dot, more than 63 bytes,
    /// or the <c>karu_</c> prefix (reserved for the platform, in any letter case).</summary>
    public const string MappedName = "KARU717";
    /// <summary>A column mapped twice within one mapped entity across id, columns, owner, softDelete and ignore.</summary>
    public const string ColumnTwice = "KARU718";
    /// <summary>A table mapped by two entities, or a mapped table that is the derived table of a managed entity.</summary>
    public const string TableTwice = "KARU719";
    /// <summary>A storage key the declared dialects cannot honour: a schema or sequence with a SQLite data source, a physical
    /// type without the file's <c>dialect</c>, or a <c>dialect</c> that infra/datasources.yaml does not declare.</summary>
    public const string StorageDialect = "KARU720";
    /// <summary>A key generation that does not fit the application model's id: <c>generate: none</c> with a generated id,
    /// <c>identity</c>, <c>default</c> or <c>sequence</c> with an assigned id, or <c>identity</c> or <c>sequence</c> with a
    /// uuid id. A read-only entity's <c>generate</c> is not checked.</summary>
    public const string KeyGeneration = "KARU721";
    /// <summary>A managed entity that carries a storage override (<c>table</c>, <c>columns</c>, <c>id</c> and the like): a
    /// managed entity keeps its derived names, so the override needs <c>mode: mapped</c>.</summary>
    public const string ManagedOverride = "KARU722";
    /// <summary>A write of an entity that its storage file makes read-only or delete-disabled: a command, a handler
    /// <c>data.creates</c> entry, a create, update or delete permission, or a form page on a read-only entity; a delete command
    /// or delete permission on a delete-disabled one.</summary>
    public const string ReadOnlyWrite = "KARU723";
    /// <summary>An inconsistent delete strategy: <c>delete: hard</c> together with a soft-delete column, members of one
    /// aggregate with different delete behaviour, an aggregate that mixes managed and mapped entities, or <c>readOnly</c> on
    /// a child entity.</summary>
    public const string DeleteStrategy = "KARU724";
    /// <summary>A <c>platformSchema</c> a data source cannot take: the key on a sqlite data source (SQLite keeps platform tables in
    /// the database file), a name starting with <c>pg_</c>, which PostgreSQL reserves, or a name SQL Server reserves
    /// (<c>sys</c>, <c>guest</c>, <c>information_schema</c>, a <c>db_</c> prefix).</summary>
    public const string PlatformSchema = "KARU725";
    /// <summary>Warning: a postgresql data source without <c>platformSchema</c> in a model with a mapped entity, so the platform
    /// tables would be created next to the mapped tables.</summary>
    public const string PlatformSchemaMissing = "KARU726";
    /// <summary>A feature a dialect does not run yet: a mapped entity while a sqlserver data source is declared (sql queries run on SQL Server).</summary>
    public const string NotYetOnDialect = "KARU727";
    /// <summary>A unique string, string id, composite key or unique enum whose index or key would exceed what a declared dialect
    /// stores (SQL Server: 1,700 bytes per index key, 900 per primary key).</summary>
    public const string KeySizeAboveDialect = "KARU728";

    // 8xx state machines, commands and permissions
    /// <summary>A state machine key names no entity or field of the feature, or a field that is not an enum.</summary>
    public const string StateMachineTarget = "KARU801";
    /// <summary>A state or next state of a state machine is not a value of its field.</summary>
    public const string StateValue = "KARU802";
    /// <summary>A state field declares no default.</summary>
    public const string StateDefault = "KARU803";
    /// <summary>A transition on an entity without a state machine, a command field without a state machine, or an
    /// entity with several state machines and no field.</summary>
    public const string TransitionTarget = "KARU804";
    /// <summary>A transition's from → to is not an allowed move of the state machine.</summary>
    public const string MoveNotAllowed = "KARU805";
    /// <summary>An allowed move of a state machine that no command makes.</summary>
    public const string MoveWithoutCommand = "KARU806";
    /// <summary>A command with none of transition, sets, handler or kind (rules and emits alone do nothing); kind with
    /// transition, input or sets; availableWhen on kind: create; or two commands of one kind on one entity.</summary>
    public const string CommandShape = "KARU807";
    /// <summary>A sets target that is not a declared field of the entity, or is a state field.</summary>
    public const string SetsTarget = "KARU808";
    /// <summary>A sets value that is an unknown token, an undeclared $input, of a type that does not fit the target, or
    /// $user without roles.</summary>
    public const string SetsValue = "KARU809";
    /// <summary>A permissions key that names no entity or command of the feature, names a kind command, or has the
    /// wrong shape (a list for an entity, a block for a command).</summary>
    public const string PermissionTarget = "KARU810";
    /// <summary>A role in permissions or in a dev user that app.yaml does not declare.</summary>
    public const string UndeclaredRole = "KARU811";
    /// <summary>Roles are declared and a custom command has no permissions entry, so no role may run it (warning).</summary>
    public const string CommandWithoutRoles = "KARU812";
    /// <summary>System used as an app/dev role, CRUD permission or mixed custom-command permission.</summary>
    public const string SystemPermission = "KARU813";
    /// <summary>An approval's entity is not own-feature, has zero/multiple machines or has no such trigger state.</summary>
    public const string ApprovalTarget = "KARU814";
    /// <summary>An approval step needs a declared ordinary role or a matching own-feature approver resolver.</summary>
    public const string ApprovalApprover = "KARU815";
    /// <summary>An approval completion must name a System-only custom command on the approval's entity.</summary>
    public const string ApprovalCompletion = "KARU816";
    /// <summary>An unknown/non-string completion binding or an unbound required command input.</summary>
    public const string ApprovalInput = "KARU817";
    /// <summary>A notification trigger: an unknown event or approval, an unknown approval event (use requested,
    /// decided, escalated or completed; escalated needs a step that escalates), an unknown step, a step on completed or on an event trigger.</summary>
    public const string NotificationTrigger = "KARU818";
    /// <summary>A notification recipient: approvers without approval event requested, requester without an approval
    /// trigger, a role that is undeclared or System, or a role when the model declares no roles.</summary>
    public const string NotificationRecipient = "KARU819";
    /// <summary>A notification message placeholder: a reference, an unknown or non-stored computed field, an unclosed or
    /// stray brace, or a field the triggering event's record does not carry.</summary>
    public const string NotificationPlaceholder = "KARU820";
    /// <summary>A step's <c>escalate</c>: an <c>after</c> that is not an ISO 8601 duration in days, hours and minutes of at
    /// least PT1M, or a role that is undeclared, System, the step's own approver role, or not allowed to read the
    /// approval's entity.</summary>
    public const string ApprovalEscalation = "KARU821";
    /// <summary>A sql query reads an entity that has a row filter without <c>unfiltered: true</c>, or declares
    /// <c>unfiltered: true</c> although no entity it reads has a row filter.</summary>
    public const string SqlUnfiltered = "KARU822";
    /// <summary>A sql query without a permission entry, with <c>System</c> in it, or declared in a model without
    /// roles.</summary>
    public const string SqlPermission = "KARU823";

    // 9xx contracts and extensions: the model side (901-908, YAML), the implementation side (911-920, extensions/) and
    // 921-927 handlers, events and subscribers (YAML)
    /// <summary>A contract's shape: a calculation without output, a rule with one, a calculation, rule or command
    /// handler without input, a command handler or event handler with an output, an event handler without event or
    /// with an input, an approver resolver without input or with output/event, <c>event</c> on a kind other than an event handler, or an input that is not an entity of the
    /// contract's own feature.</summary>
    public const string ContractShape = "KARU901";
    /// <summary>A <c>computed</c> value that names no contract of the feature, a rule, a calculation on another entity,
    /// or a calculation whose output differs from the field's type.</summary>
    public const string ComputedTarget = "KARU902";
    /// <summary>A computed field with a key it may not declare, <c>stored</c> without <c>computed</c>, a type a
    /// calculation cannot return, <c>renamedFrom</c> on a field that is not stored, or <c>computed</c>/<c>stored</c> on
    /// a command input.</summary>
    public const string ComputedShape = "KARU903";
    /// <summary>A <c>rules</c> item that names no contract, a calculation, a rule on another entity or an earlier item
    /// again, or <c>rules</c> on a delete command.</summary>
    public const string RuleTarget = "KARU904";
    /// <summary>A <c>reads</c> item that names no entity (a query, command, contract or page, or an unknown name), or a
    /// feature that app.yaml does not list.</summary>
    public const string ReadsTarget = "KARU905";
    /// <summary><c>reads</c> makes features depend on each other in a cycle.</summary>
    public const string ReadsCycle = "KARU906";
    /// <summary>A computed field that is not stored, used in a query, condition, user filter or view.</summary>
    public const string NotStoredInQuery = "KARU907";
    /// <summary>A contract that nothing uses (warning): a calculation no computed field names, a rule no rules list
    /// names, a command handler no command's <c>handler</c> names, an event handler no subscriber names, or an approver
    /// resolver no approval step names.</summary>
    public const string UnusedContract = "KARU908";
    /// <summary>An entity's <c>rowFilter</c> that names no rowFilter contract of its feature for that entity: a name
    /// that is no contract (with a suggestion), a contract of another kind, a row filter for another entity, or
    /// <c>rowFilter</c> on a child entity.</summary>
    public const string RowFilterTarget = "KARU909";
    /// <summary>A folder or file under extensions/ that is not an extension project folder (warning).</summary>
    public const string ExtensionFolder = "KARU911";
    /// <summary>An extension project with no bin/Debug or bin/Release net10.0 build output.</summary>
    public const string ExtensionNotBuilt = "KARU912";
    /// <summary>An extension project's DLL is older than its newest source file (warning).</summary>
    public const string ExtensionStale = "KARU913";
    /// <summary>An extension DLL could not be loaded.</summary>
    public const string ExtensionLoadFailed = "KARU914";
    /// <summary>A declared contract that no extension class implements.</summary>
    public const string ContractNotImplemented = "KARU915";
    /// <summary>An extension class implements a contract the model does not declare.</summary>
    public const string UnknownContract = "KARU916";
    /// <summary>An extension class implements a contract as a rule that the model declares as a calculation, or the
    /// other way round.</summary>
    public const string ContractKind = "KARU917";
    /// <summary>A calculation class returns a type other than its contract's output.</summary>
    public const string ContractOutput = "KARU918";
    /// <summary>A second extension class implements a contract that is already implemented.</summary>
    public const string DuplicateImplementation = "KARU919";
    /// <summary>An extension class that cannot be used: no [KaruContract] attribute, not public, or no public
    /// parameterless constructor.</summary>
    public const string UnusableImplementation = "KARU920";
    /// <summary>A command's <c>handler</c> that names no contract (or an unknown feature), a contract that is not a
    /// command handler, or a command handler whose input is not the command's <c>on</c> entity.</summary>
    public const string HandlerTarget = "KARU921";
    /// <summary>A contract's <c>event</c> that names no event of its feature, or an unknown feature.</summary>
    public const string ContractEvent = "KARU922";
    /// <summary>An <c>emits</c> item that names no event of the command's feature, an event of another feature, or an
    /// event listed twice.</summary>
    public const string EmitsTarget = "KARU923";
    /// <summary>An event field that an emitting command cannot fill: neither an input of the command nor a field of its
    /// entity, a different type, a reference, or a field that is calculated on read and not stored.</summary>
    public const string EventPayload = "KARU924";
    /// <summary>A subscriber whose <c>on</c> names no event (or an unknown feature), or whose <c>handler</c> is not an
    /// event handler contract of the subscriber's own feature.</summary>
    public const string SubscriberTarget = "KARU925";
    /// <summary>A subscriber whose handler handles another event than its <c>on</c>, or a handler subscribed twice.</summary>
    public const string SubscriberEvent = "KARU926";
    /// <summary>An event that no command lists in <c>emits</c> (warning).</summary>
    public const string UnemittedEvent = "KARU927";
    /// <summary>A notification channel adapter (infra/notifications.yaml) that no extension project provides as a usable
    /// class implementing the channel contract: unknown, ambiguous, abstract or without a public parameterless
    /// constructor, or named like a built-in adapter.</summary>
    public const string ChannelAdapter = "KARU928";
    /// <summary>A port field whose type is not a port field type: an unknown name (with a did-you-mean hint), an entity, an
    /// enum, a reference, or a value object of an unknown feature. Port fields take string, int, decimal, bool, date,
    /// datetime and value objects.</summary>
    public const string PortDeclaration = "KARU929";
    /// <summary>A <c>uses</c> item that names no port (with a did-you-mean or a hint to qualify a port of another
    /// feature) or is listed twice, or <c>uses</c> on a contract that is not a command handler (event handlers run inside
    /// the command's transaction and make no outside calls, ADR-0028).</summary>
    public const string UsesTarget = "KARU930";
    /// <summary>A port adapter (infra/connectors.yaml) that no extension project provides as a usable class deriving from
    /// PortAdapter: unknown, ambiguous, abstract or without a public parameterless constructor, failing to construct, or
    /// missing a setting it declares it needs.</summary>
    public const string PortAdapter = "KARU931";
    /// <summary>An adapter class whose methods do not fit the port's operations: a missing operation, a duplicate method, a
    /// wrong signature, or input and output types that do not match the declared fields (reported at the adapter source).</summary>
    public const string AdapterOperation = "KARU932";
    /// <summary>A job contract (infra/jobs.yaml) that no extension project provides as a usable class deriving from
    /// ScheduledJob: unknown (with a did-you-mean hint), ambiguous, not public, abstract or without a public parameterless
    /// constructor, or failing to construct. Reported at the contract key.</summary>
    public const string JobClass = "KARU933";
    /// <summary>The <c>claimMapping</c> of the provider in infra/identity.yaml names no usable identity adapter: no class of
    /// that name deriving from IdentityAdapter in the extension projects (with a did-you-mean when one is close), two such
    /// classes, a class that is not public, is abstract or has no public parameterless constructor, or a constructor that
    /// throws.</summary>
    public const string IdentityAdapterClass = "KARU934";
}
