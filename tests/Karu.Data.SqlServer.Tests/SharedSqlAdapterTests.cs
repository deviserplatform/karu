using Karu.Tests;

namespace Karu.Data.SqlServer.Tests;

/// <summary>The rewriting of the shared tests' portable setup SQL for SQL Server (<see cref="SharedSqlAdapter"/>), without a server.</summary>
public class SharedSqlAdapterTests
{
    private const string Bin2 = "COLLATE Latin1_General_100_BIN2";

    private static string Adapt(string sql, bool identity = false) => SharedSqlAdapter.Adapt(sql, _ => identity);

    [Fact]
    public void A_text_column_of_a_new_table_becomes_nvarchar_max_with_the_BIN2_collation()
    {
        Assert.Equal($"CREATE TABLE t (id bigint, status nvarchar(max) {Bin2}, name nvarchar(max) {Bin2} NOT NULL)",
            Adapt("CREATE TABLE t (id bigint, status TEXT, name TEXT NOT NULL)"));
    }

    [Fact]
    public void A_unique_or_key_text_column_is_sized_so_that_it_can_be_indexed()
    {
        Assert.Equal($"CREATE TABLE t (sku nvarchar(450) {Bin2} UNIQUE, k nvarchar(450) {Bin2} PRIMARY KEY)",
            Adapt("CREATE TABLE t (sku TEXT UNIQUE, k TEXT PRIMARY KEY)"));
    }

    [Fact]
    public void A_column_named_text_and_an_alias_named_Text_are_kept()
    {
        Assert.Equal($"CREATE TABLE e (id bigint, text nvarchar(max) {Bin2} NOT NULL)", Adapt("CREATE TABLE e (id bigint, text TEXT NOT NULL)"));
        Assert.Equal("SELECT n.message_text AS Text FROM n", Adapt("SELECT n.message_text AS Text FROM n"));
    }

    [Fact]
    public void Concatenation_with_two_pipes_between_spaces_becomes_a_plus()
    {
        Assert.Equal("SELECT CAST(a AS nvarchar(max)) + ',' + CAST(b AS nvarchar(max)) + '|' + c FROM t",
            Adapt("SELECT CAST(a AS TEXT) || ',' || CAST(b AS TEXT) || '|' || c FROM t"));
        Assert.Equal("SELECT '||' FROM t", Adapt("SELECT '||' FROM t"));
    }

    [Fact]
    public void A_cast_to_text_becomes_nvarchar_max_and_a_count_is_a_bigint()
    {
        Assert.Equal("SELECT CAST(deleted_at AS nvarchar(max)) FROM t", Adapt("SELECT CAST(deleted_at AS TEXT) FROM t"));
        Assert.Equal("SELECT COUNT_BIG(*) FROM t", Adapt("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public void Rename_table_and_the_reserved_alias_Key_are_written_for_SQL_Server()
    {
        Assert.Equal("EXEC sp_rename 'catalogue_product', 'catalogue_item'", Adapt("ALTER TABLE catalogue_product RENAME TO catalogue_item"));
        Assert.Equal("SELECT n.message_key AS [Key] FROM n", Adapt("SELECT n.message_key AS Key FROM n"));
    }

    [Fact]
    public void An_insert_of_explicit_ids_into_an_identity_table_switches_IDENTITY_INSERT_on_for_that_statement_only()
    {
        Assert.Equal("SET IDENTITY_INSERT \"t\" ON; INSERT INTO t(id,name) VALUES (1,'a'); SET IDENTITY_INSERT \"t\" OFF; SELECT 1",
            Adapt("INSERT INTO t(id,name) VALUES (1,'a'); SELECT 1", identity: true));
        Assert.Equal("INSERT INTO t(id,name) VALUES (1,'a'); SELECT 1", Adapt("INSERT INTO t(id,name) VALUES (1,'a'); SELECT 1", identity: false));
        Assert.Equal("INSERT INTO t(name) VALUES ('a')", Adapt("INSERT INTO t(name) VALUES ('a')", identity: true));
    }

    [Fact]
    public void A_table_created_with_IDENTITY_in_the_same_batch_needs_no_catalogue_lookup()
    {
        var sql = Adapt("CREATE TABLE t (id bigint IDENTITY(1,1) PRIMARY KEY, name nvarchar(10)); INSERT INTO t(id,name) VALUES (1,'a'); DBCC CHECKIDENT ('t', RESEED, 1)");
        Assert.Contains("SET IDENTITY_INSERT \"t\" ON; INSERT INTO t(id,name) VALUES (1,'a'); SET IDENTITY_INSERT \"t\" OFF;", sql);
    }

    [Fact]
    public void SQL_that_needs_no_change_is_sent_unchanged()
    {
        const string sql = "SELECT id, status FROM catalogue_product WHERE status = 'TEXT' AND name LIKE '%COUNT%'";
        Assert.Equal(sql, Adapt(sql));
    }
}
