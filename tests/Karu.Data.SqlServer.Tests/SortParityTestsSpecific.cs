using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// Sort parity hazards of SQL Server against SQLite (design D17; spike findings F5 and F6). The text columns are
/// <c>Latin1_General_100_BIN2</c>.
/// </summary>
public class SortParityTestsSpecific
{
    private static readonly EntityDef Item = new("sortparity", "Item",
    [
        new FieldDef("label", FieldType.String, "label", Label.ForField("sortparity", "Item", "label"), required: false, max: 50),
    ]);

    private static List<string?> Labels(Karu.Tests.TestDb db, string direction, params string?[] values)
    {
        using (var c = db.Open()) G5Models.CreateTables(db.Provider, c, Item);
        var service = new RecordService(db.Provider, G5Models.Model(Item));
        foreach (var value in values)
        {
            var created = service.Create(Item, G5Models.Body(("label", value)));
            Assert.True(created.IsValid, string.Join("; ", created.Errors));
        }
        var list = service.List(Item, new ListRequest(Sort: "label", Dir: direction));
        return list.Items.Select(i => i.TryGetValue("label", out var v) ? v as string : null).ToList();
    }

    [DbFact]
    public void Null_sorts_first_ascending_and_last_descending_like_SQLite()
    {
        using var db = new Karu.Tests.TestDb();
        Assert.Equal([null, "a", "b"], Labels(db, "asc", "b", null, "a"));
        using var db2 = new Karu.Tests.TestDb();
        Assert.Equal(["b", "a", null], Labels(db2, "desc", "b", null, "a"));
    }

    [DbFact]
    public void F5_above_U_FFFF_sorts_before_U_E000_to_U_FFFF_unlike_SQLite()
    {
        // BIN2 orders by UTF-16 code unit: the surrogate pair of U+1F600 (D83D DE00) comes before U+FB01 (the ligature fi).
        // SQLite's BINARY orders by code point and puts U+1F600 after U+FB01.
        using var db = new Karu.Tests.TestDb();
        Assert.Equal(["😀", "ﬁ"], Labels(db, "asc", "ﬁ", "😀"));
        Assert.Equal(-1, Math.Sign(string.CompareOrdinal("😀", "ﬁ")));
    }

    [DbFact]
    public void F6_values_that_differ_only_in_trailing_spaces_tie_and_fall_back_to_the_next_sort_key()
    {
        using var db = new Karu.Tests.TestDb();
        // Both orders tie on the label, so the id (creation order) decides.
        Assert.Equal(["a ", "a"], Labels(db, "asc", "a ", "a"));
    }
}
