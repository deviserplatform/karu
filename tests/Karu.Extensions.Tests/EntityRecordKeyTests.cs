using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

/// <summary>The key members of the SDK types (add-record-keys task 7.1): <c>Key</c>, <c>SourceKey</c>, <c>RecordRef.Key</c>
/// and <c>JobRow.Key</c> for integer, uuid and string records, and the long members that keep working for integers.</summary>
public class EntityRecordKeyTests
{
    static readonly Guid ShipperGuid = Guid.Parse("0b6c1d52-3f0e-4a8e-9c3a-5a1f0c2d7e11");

    static readonly EntitySchema Shipper = new("Logistics.Shipper",
        [new("id", FieldKind.Id, Key: RecordKeyPartType.Uuid), new("name", FieldKind.String)]);

    static readonly EntitySchema Territory = new("Logistics.Territory",
        [new("id", FieldKind.Id, Key: RecordKeyPartType.String), new("shipper", FieldKind.Ref, Key: RecordKeyPartType.Uuid)]);

    static EntityRecord Of(EntitySchema schema, object? id) =>
        EntityRecord.Create(schema, new Dictionary<string, object?> { ["id"] = id });

    [Fact]
    public void Integer_record_has_Key_and_Id()
    {
        var record = Record("""{"id":7}""");
        Assert.Equal(RecordKey.Of(7), record.Key);
        Assert.Equal(7L, record.Id);
        Assert.Equal("Catalogue.Product#7", record.ToString());
        Assert.Equal(7L, record.Get<long>("id"));
        // Not saved yet: neither is set.
        Assert.Null(Record("""{"sku":"TV"}""").Key);
        Assert.Null(Record("""{"sku":"TV"}""").Id);
        Assert.Equal("Catalogue.Product#new", Record("""{"sku":"TV"}""").ToString());
    }

    [Fact]
    public void Uuid_record_has_Key_and_Id_throws_naming_Key()
    {
        var record = Of(Shipper, ShipperGuid);
        Assert.Equal(RecordKey.Of(ShipperGuid), record.Key);
        Assert.Equal(RecordKeyPartType.Uuid, record.Key!.Types[0]);
        var e = Assert.Throws<InvalidOperationException>(() => record.Id);
        Assert.Equal("The key of Logistics.Shipper is uuid, not an integer; use Key.", e.Message);
        Assert.Equal($"Logistics.Shipper#{ShipperGuid}", record.ToString());
        Assert.Equal(RecordKey.Of(ShipperGuid), record.Get<RecordKey>("id"));
    }

    [Fact]
    public void String_record_has_Key_and_Id_throws_naming_Key()
    {
        var record = Of(Territory, RecordKey.Of("EU/WEST"));
        Assert.Equal(RecordKey.Of("EU/WEST"), record.Key);
        Assert.Equal("EU/WEST", record.Key!.AsString());
        var e = Assert.Throws<InvalidOperationException>(() => record.Id);
        Assert.Equal("The key of Logistics.Territory is string, not an integer; use Key.", e.Message);
        Assert.Contains("Key", e.Message);
        Assert.Equal("Logistics.Territory#EU/WEST", record.ToString());
        Assert.Null(Of(Territory, null).Key);
        Assert.Null(Of(Territory, null).Id);
        // A long read of a key that is not an integer is a type error, not a silent cast.
        var read = Assert.Throws<FieldTypeException>(() => record.Get<long>("id"));
        Assert.Contains("RecordKey", read.Message);
    }

    [Fact]
    public void Event_source_has_SourceKey_and_SourceId_throws_for_other_keys()
    {
        var values = new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m };
        var integer = EventRecord.Create(ProductRepriced, "Catalogue.Product", 7, values);
        Assert.Equal(RecordKey.Of(7), integer.SourceKey);
        Assert.Equal(7L, integer.SourceId);
        Assert.Equal(RecordKey.Of(7), EventRecord.Create(ProductRepriced, "Catalogue.Product", 7L, values).SourceKey);

        var uuid = EventRecord.Create(ProductRepriced, "Logistics.Shipper", RecordKey.Of(ShipperGuid), values);
        Assert.Equal(RecordKey.Of(ShipperGuid), uuid.SourceKey);
        var text = Assert.Throws<InvalidOperationException>(() => uuid.SourceId);
        Assert.Contains("not an integer; use Key.", text.Message);

        var str = EventRecord.Create(ProductRepriced, "Logistics.Territory", RecordKey.Of("EU/WEST"), values);
        Assert.Equal("EU/WEST", str.SourceKey.AsString());
        Assert.Throws<InvalidOperationException>(() => str.SourceId);
        Assert.Throws<ArgumentOutOfRangeException>(() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 0, values));
        Assert.Throws<ArgumentNullException>(() => EventRecord.Create(ProductRepriced, "Catalogue.Product", (RecordKey)null!, values));
    }

    [Fact]
    public void RecordRef_has_Key_and_Id_for_integers_only()
    {
        var integer = new RecordRef(3, "Lumina");
        Assert.Equal(RecordKey.Of(3), integer.Key);
        Assert.Equal(3L, integer.Id);
        Assert.Equal(new RecordRef(RecordKey.Of(3), "Lumina"), integer);
        Assert.Equal("RecordRef { Id = 3, Display = Lumina }", integer.ToString());
        var (key, display) = integer;
        long asLong = key; // the deconstructed key still converts to long
        Assert.Equal((3L, "Lumina"), (asLong, display));

        var uuid = new RecordRef(RecordKey.Of(ShipperGuid), "Fast");
        Assert.Equal(RecordKey.Of(ShipperGuid), uuid.Key);
        var e = Assert.Throws<InvalidOperationException>(() => uuid.Id);
        Assert.Contains("uuid, not an integer; use Key.", e.Message);
        Assert.Equal($"RecordRef {{ Key = {ShipperGuid}, Display = Fast }}", uuid.ToString());

        var str = new RecordRef(RecordKey.Of("EU/WEST"), "Europe West");
        Assert.Throws<InvalidOperationException>(() => str.Id);
        Assert.NotEqual(new RecordRef(RecordKey.Of("7"), "x"), new RecordRef(7, "x")); // a string "7" is not the integer 7
        Assert.Throws<ArgumentNullException>(() => new RecordRef((RecordKey)null!, "x"));
    }

    [Fact]
    public void JobRow_has_Key_and_Id_for_integers_only()
    {
        var integer = new JobRow(7, ("sku", "TV-55"));
        Assert.Equal(RecordKey.Of(7), integer.Key);
        Assert.Equal(7L, integer.Id);
        Assert.Equal("row 7", integer.ToString());
        Assert.Equal(RecordKey.Of(7), new JobRow(7L, new Dictionary<string, object?> { ["sku"] = "x" }).Key);

        var uuid = new JobRow(RecordKey.Of(ShipperGuid), ("name", "Fast"));
        Assert.Equal(RecordKey.Of(ShipperGuid), uuid.Key);
        Assert.Throws<InvalidOperationException>(() => uuid.Id);
        Assert.Equal($"row {ShipperGuid}", uuid.ToString());

        var str = new JobRow(RecordKey.Of("EU/WEST"), new Dictionary<string, object?> { ["name"] = "Europe West" });
        Assert.Equal("EU/WEST", str.Key.AsString());
        var e = Assert.Throws<InvalidOperationException>(() => str.Id);
        Assert.Equal("The key of row EU/WEST is string, not an integer; use Key.", e.Message);
        Assert.Equal("Europe West", str.Get<string>("name"));
        Assert.Contains("Job row 'EU/WEST' has no field 'nam'", Assert.Throws<UnknownFieldException>(() => str["nam"]).Message);
    }

    sealed class RecordingData : IHandlerData
    {
        public List<(string Command, RecordKey Key)> Runs { get; } = [];
        public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100) => new([], 0);
        public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values) => 5;
        public void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null) => Runs.Add((command, key));
    }

    [Fact]
    public void Handler_data_Run_with_a_long_forwards_to_the_key_overload()
    {
        var recording = new RecordingData();
        IHandlerData data = recording;
        data.Run("Catalogue.X", 7);
        data.Run("Catalogue.X", 8L);
        data.Run("Catalogue.X", RecordKey.Of("EU/WEST"));
        data.Run("Catalogue.X", RecordKey.Of(ShipperGuid), new Dictionary<string, object?>());
        Assert.Equal([("Catalogue.X", RecordKey.Of(7)), ("Catalogue.X", RecordKey.Of(8)),
            ("Catalogue.X", RecordKey.Of("EU/WEST")), ("Catalogue.X", RecordKey.Of(ShipperGuid))], recording.Runs);
        long id = data.Create("Catalogue.Y", new Dictionary<string, object?>()); // still compiles for an integer key
        Assert.Equal(5L, id);
    }

    sealed class LongOnlyContext : JobContext
    {
        public List<long> Ids { get; } = [];
        public override string Job => "J";
        public override string Contract => "C";
        public override long RunId => 1;
        public override DateTime UtcNow => DateTime.UnixEpoch;
        public override CancellationToken CancellationToken => CancellationToken.None;
        public override JobQueryPage Query(string query, int page = 1, int size = 100) => new([], 0, page, size);
        public override JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null)
        {
            Ids.Add(id);
            return JobCommandResult.Success();
        }
    }

    [Fact]
    public void Job_context_Run_with_a_key_reaches_the_long_overload_for_integers()
    {
        var context = new LongOnlyContext();
        Assert.True(context.Run("C.X", 7).Ok);
        Assert.True(context.Run("C.X", 8L).Ok);
        Assert.True(context.Run("C.X", RecordKey.Of(9)).Ok);
        Assert.Equal([7L, 8L, 9L], context.Ids);
        var e = Assert.Throws<InvalidCastException>(() => context.Run("C.X", RecordKey.Of("EU/WEST")));
        Assert.Contains("string key", e.Message);
    }

    [Fact]
    public void Subscriber_writes_carry_a_key()
    {
        var result = SubscriberResult.Ok
            .Run("C.X", 7)
            .Run("C.X", 8L)
            .Run("C.X", RecordKey.Of("EU/WEST"))
            .Run("C.X", RecordKey.Of(ShipperGuid));
        var writes = result.Writes.Cast<RunWrite>().ToArray();
        Assert.Equal([RecordKey.Of(7), RecordKey.Of(8), RecordKey.Of("EU/WEST"), RecordKey.Of(ShipperGuid)], writes.Select(w => w.Key));
        Assert.Equal(7L, writes[0].Id);
        Assert.Equal(new RunWrite("C.X", 7), writes[0]);
        Assert.Throws<InvalidOperationException>(() => writes[2].Id);
        Assert.Throws<InvalidOperationException>(() => writes[3].Id);
        Assert.Contains("Key = EU/WEST", writes[2].ToString());
        Assert.Contains("Id = 7", writes[0].ToString());
    }

    [Fact]
    public void Write_request_run_has_Key_and_Id_for_integers_only()
    {
        var integer = new WriteRequest.Run("C.X", 7, []);
        Assert.Equal((RecordKey.Of(7), 7L), (integer.Key, integer.Id));
        var str = new WriteRequest.Run("C.X", RecordKey.Of("EU/WEST"), []);
        Assert.Equal("EU/WEST", str.Key.AsString());
        Assert.Throws<InvalidOperationException>(() => str.Id);
        Assert.Throws<ArgumentNullException>(() => new WriteRequest.Run("C.X", (RecordKey)null!, []));
    }
}
