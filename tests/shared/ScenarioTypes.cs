namespace Karu.Tests;

/// <summary>
/// The column types and expressions in which the hand-written tables of the shared record-key, composite-key and mapped-record
/// scenarios differ between the providers. Each provider test project holds its own instance in
/// <c>Dialect.MappedTypes</c> (<c>SharedSupport/Dialect.MappedTables.cs</c>); the scenarios build their CREATE TABLE text from it.
/// </summary>
/// <param name="Uuid">The type of a uuid key column.</param>
/// <param name="UuidDefault">The <c>DEFAULT</c> clause that fills a uuid key.</param>
/// <param name="Text">The type of a short text column of the record-key tables.</param>
/// <param name="ShortText">The type of a text column of the composite-key tables.</param>
/// <param name="PlainText">The type of a text column of the mapped-record tables.</param>
/// <param name="Key">The type of a string key column of at most 20 characters, compared in byte order.</param>
/// <param name="TagKey">The type of the column that references the string key of <c>sales_tag</c>.</param>
/// <param name="Int">The type of a 32-bit integer column.</param>
/// <param name="BigInt">The type of a 64-bit integer column.</param>
/// <param name="Identity">The type and generation of a generated 64-bit key column (without <c>PRIMARY KEY</c>).</param>
/// <param name="Timestamp">The type of a timestamp column.</param>
/// <param name="Decimal">The type of a <c>numeric(12,2)</c> column.</param>
/// <param name="Bool">The type of a flag column.</param>
/// <param name="IdentityKey">The column definition of a generated primary key of the given integer type.</param>
/// <param name="SmallInt">The type of a 16-bit integer column.</param>
/// <param name="SequenceDdl">The statements that create the sequence <c>employee_seq</c> (start 100) and the table
/// <c>employees</c>; empty where sequences do not exist.</param>
internal sealed record ScenarioTypes(string Uuid, string UuidDefault, string Text, string ShortText, string PlainText, string Key,
    string TagKey, string Int, string BigInt, string Identity, string Timestamp, string Decimal, string Bool, string SmallInt,
    Func<string, string> IdentityKey, string SequenceDdl);
